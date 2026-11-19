using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Offers.Domain;

/// <summary>A folder for additional offer files (recruitment tasks, correspondence, notes, …).</summary>
public sealed class OfferFolder : UserOwnedEntity, ISoftDeletable
{
    private OfferFolder()
    {
    }

    public OfferFolder(Guid id, Guid userId, Guid offerId, Guid? parentId, string name, FolderKind kind, int sortOrder)
        : base(id, userId)
    {
        OfferId = offerId;
        ParentId = parentId;
        Rename(name);
        Kind = kind;
        SortOrder = sortOrder;
    }

    public Guid OfferId { get; private set; }

    public Guid? ParentId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public FolderKind Kind { get; private set; }

    public int SortOrder { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    public void MarkDeleted(DateTimeOffset at) => DeletedAt ??= at;

    /// <summary>Guesses the kind of a template folder from its (English or Polish) name.</summary>
    public static FolderKind KindFromName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var value = name.Trim().ToLowerInvariant();
        return value switch
        {
            "cv" or "cvs" => FolderKind.Cv,
            _ when value.Contains("task", StringComparison.Ordinal) || value.Contains("zadani", StringComparison.Ordinal) => FolderKind.RecruitmentTask,
            _ when value.Contains("correspond", StringComparison.Ordinal) || value.Contains("korespond", StringComparison.Ordinal) || value.Contains("mail", StringComparison.Ordinal) => FolderKind.Correspondence,
            _ when value.Contains("note", StringComparison.Ordinal) || value.Contains("notat", StringComparison.Ordinal) => FolderKind.Notes,
            "other" or "inne" => FolderKind.Other,
            _ => FolderKind.Custom,
        };
    }
}
