using Jmac.Desktop.Core.Offers;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Desktop.Infrastructure.Local;

/// <summary>A recruitment stage in the local copy.</summary>
public sealed class LocalStage
{
    public StageId Id { get; set; }

    public required string LabelPl { get; set; }

    public required string LabelEn { get; set; }

    public required string Color { get; set; }

    public int SortPriority { get; set; }

    public bool IsActivePipeline { get; set; }

    public bool IsTerminal { get; set; }
}

/// <summary>An offer in the local copy: the list fields always, the details once they were read.</summary>
public sealed class LocalOffer
{
    public Guid Id { get; set; }

    public required string Title { get; set; }

    public required string Company { get; set; }

    public string? Location { get; set; }

    public WorkMode WorkMode { get; set; }

    public OfferSource Source { get; set; }

    public string? SourceUrl { get; set; }

    public StageId Stage { get; set; }

    public DateTimeOffset? AppliedAt { get; set; }

    public decimal? SalaryMin { get; set; }

    public decimal? SalaryMax { get; set; }

    public string? SalaryCurrency { get; set; }

    public SalaryPeriod? SalaryPeriod { get; set; }

    public byte? Rating { get; set; }

    public string? CvLanguage { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public string? ContractTypes { get; set; }

    public string? Seniority { get; set; }

    public string? DescriptionText { get; set; }

    public string? ApplyUrl { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public string? Notes { get; set; }

    /// <summary>When the details were last read from the API; null when only the list fields are known.</summary>
    public DateTimeOffset? DetailsReadAt { get; set; }

    public OfferSummary ToSummary() => new(
        Id, Title, Company, Location, WorkMode, Source, SourceUrl, Stage, AppliedAt,
        SalaryMin, SalaryMax, SalaryCurrency, SalaryPeriod, Rating, CvLanguage, CreatedAt, UpdatedAt);

    public void SetSummary(OfferSummary offer)
    {
        Title = offer.Title;
        Company = offer.Company;
        Location = offer.Location;
        WorkMode = offer.WorkMode;
        Source = offer.Source;
        SourceUrl = offer.SourceUrl;
        Stage = offer.Stage;
        AppliedAt = offer.AppliedAt;
        SalaryMin = offer.SalaryMin;
        SalaryMax = offer.SalaryMax;
        SalaryCurrency = offer.SalaryCurrency;
        SalaryPeriod = offer.SalaryPeriod;
        Rating = offer.Rating;
        CvLanguage = offer.CvLanguage;
        CreatedAt = offer.CreatedAt;
        UpdatedAt = offer.UpdatedAt;
    }

    public static LocalOffer From(OfferSummary offer)
    {
        var local = new LocalOffer { Id = offer.Id, Title = offer.Title, Company = offer.Company };
        local.SetSummary(offer);
        return local;
    }
}

/// <summary>The offers and stages on this computer (SQLite).</summary>
internal sealed class OfferStore(IDbContextFactory<LocalDbContext> contexts, TimeProvider time) : IOfferStore
{
    public async Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var stages = await db.Stages.AsNoTracking().ToListAsync(cancellationToken);
        return [.. stages.OrderBy(s => s.SortPriority).Select(s => new Stage(s.Id, s.LabelPl, s.LabelEn, s.Color, s.SortPriority, s.IsActivePipeline, s.IsTerminal))];
    }

    public async Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var offers = await db.Offers.AsNoTracking().ToListAsync(cancellationToken);
        return [.. offers.Select(o => o.ToSummary())];
    }

    public async Task<OfferDetail?> GetOfferAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var offer = await db.Offers.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        return offer is null
            ? null
            : new OfferDetail(offer.ToSummary(), offer.ContractTypes, offer.Seniority, offer.DescriptionText, offer.ApplyUrl, offer.ExpiresAt, offer.Notes, ETag: null);
    }

    public async Task ReplaceAllAsync(IReadOnlyList<Stage> stages, IReadOnlyList<OfferSummary> offers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stages);
        ArgumentNullException.ThrowIfNull(offers);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        db.Stages.RemoveRange(await db.Stages.ToListAsync(cancellationToken));
        db.Stages.AddRange(stages.Select(s => new LocalStage
        {
            Id = s.Id,
            LabelPl = s.LabelPl,
            LabelEn = s.LabelEn,
            Color = s.Color,
            SortPriority = s.SortPriority,
            IsActivePipeline = s.IsActivePipeline,
            IsTerminal = s.IsTerminal,
        }));

        var existing = await db.Offers.ToDictionaryAsync(o => o.Id, cancellationToken);
        var current = offers.Select(o => o.Id).ToHashSet();
        db.Offers.RemoveRange(existing.Values.Where(o => !current.Contains(o.Id)));
        foreach (var offer in offers)
        {
            if (existing.TryGetValue(offer.Id, out var local))
            {
                local.SetSummary(offer);
            }
            else
            {
                db.Offers.Add(LocalOffer.From(offer));
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SaveAsync(OfferDetail offer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offer);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var local = await db.Offers.FirstOrDefaultAsync(o => o.Id == offer.Summary.Id, cancellationToken);
        if (local is null)
        {
            local = LocalOffer.From(offer.Summary);
            db.Offers.Add(local);
        }
        else
        {
            local.SetSummary(offer.Summary);
        }

        local.ContractTypes = offer.ContractTypes;
        local.Seniority = offer.Seniority;
        local.DescriptionText = offer.DescriptionText;
        local.ApplyUrl = offer.ApplyUrl;
        local.ExpiresAt = offer.ExpiresAt;
        local.Notes = offer.Notes;
        local.DetailsReadAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.Offers.Where(o => o.Id == id).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.Offers.ExecuteDeleteAsync(cancellationToken);
        await db.Stages.ExecuteDeleteAsync(cancellationToken);
    }
}
