using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Offers.Domain;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Jmac.Modules.Offers.Persistence;

public sealed class OffersDbContext(DbContextOptions<OffersDbContext> options, ICurrentUser currentUser)
    : ModuleDbContext(options, currentUser)
{
    public const string SchemaName = "offers";

    public override string Schema => SchemaName;

    public DbSet<ApplicationStage> Stages => Set<ApplicationStage>();

    public DbSet<Offer> Offers => Set<Offer>();

    public DbSet<OfferStageHistory> StageHistory => Set<OfferStageHistory>();

    public DbSet<OfferFolder> Folders => Set<OfferFolder>();

    public DbSet<OfferFile> Files => Set<OfferFile>();

    public DbSet<OfferReminder> Reminders => Set<OfferReminder>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<OfferFile>(file =>
        {
            file.Property(f => f.FileName).HasMaxLength(255);
            file.Property(f => f.ContentType).HasMaxLength(120).IsUnicode(false);
            file.Property(f => f.Sha256).HasMaxLength(32).IsFixedLength();
            file.Property(f => f.BlobKey).HasMaxLength(300).IsUnicode(false);
            file.Property(f => f.Status).HasConversion<byte>();
            file.Property(f => f.UploadedFrom).HasConversion<byte>();
            file.HasOne<Offer>().WithMany().HasForeignKey(f => f.OfferId).OnDelete(DeleteBehavior.Cascade);
            file.HasOne<OfferFolder>().WithMany().HasForeignKey(f => f.FolderId).OnDelete(DeleteBehavior.NoAction);
            file.HasIndex(f => new { f.OfferId, f.FolderId }).HasFilter("[DeletedAt] IS NULL");
            file.HasIndex(f => new { f.UserId, f.Sha256 });
            file.HasIndex(f => new { f.UserId, f.RowVersion });
        });

        modelBuilder.Entity<ApplicationStage>(stage =>
        {
            stage.ToTable("ApplicationStages");
            stage.HasKey(s => s.Id);
            stage.Property(s => s.Id).HasConversion<byte>().ValueGeneratedNever();
            stage.Property(s => s.Code).HasMaxLength(40).IsUnicode(false);
            stage.Property(s => s.LabelPl).HasMaxLength(60);
            stage.Property(s => s.LabelEn).HasMaxLength(60);
            stage.Property(s => s.Icon).HasMaxLength(8);
            stage.Property(s => s.Color).HasMaxLength(7).IsUnicode(false);
            stage.HasIndex(s => s.Code).IsUnique();
            stage.HasData(ApplicationStage.All);
        });

        modelBuilder.Entity<Offer>(offer =>
        {
            offer.Property(o => o.Source).HasConversion<byte>();
            offer.Property(o => o.SourceUrl).HasMaxLength(2048);
            offer.Property(o => o.NormalizedUrl).HasMaxLength(2048);
            offer.Property(o => o.UrlHash).HasMaxLength(32).IsFixedLength();
            offer.Property(o => o.SourceExternalId).HasMaxLength(200);
            offer.Property(o => o.ApplyUrl).HasMaxLength(2048);
            offer.Property(o => o.Title).HasMaxLength(300);
            offer.Property(o => o.Company).HasMaxLength(200);
            offer.Property(o => o.CompanyKey).HasMaxLength(200);
            offer.Property(o => o.Location).HasMaxLength(200);
            offer.Property(o => o.WorkMode).HasConversion<byte>();
            offer.Property(o => o.ContractTypes).HasMaxLength(200);
            offer.Property(o => o.Seniority).HasMaxLength(60);
            offer.Property(o => o.SalaryMin).HasPrecision(12, 2);
            offer.Property(o => o.SalaryMax).HasPrecision(12, 2);
            offer.Property(o => o.SalaryCurrency).HasMaxLength(3).IsUnicode(false);
            offer.Property(o => o.SalaryPeriod).HasConversion<byte>();
            offer.Property(o => o.DescriptionText).HasColumnType("nvarchar(max)");
            offer.Property(o => o.DescriptionMarkdown).HasColumnType("nvarchar(max)");
            offer.Property(o => o.StageId).HasConversion<byte>();
            offer.Property(o => o.CvLanguage).HasMaxLength(2).IsUnicode(false);
            offer.Property(o => o.Notes).HasColumnType("nvarchar(max)");

            offer.HasOne<ApplicationStage>().WithMany().HasForeignKey(o => o.StageId).OnDelete(DeleteBehavior.Restrict);

            // Hard duplicate rules (ADR-0007): one live offer per normalized URL and per portal posting ID.
            offer.HasIndex(o => new { o.UserId, o.UrlHash })
                .IsUnique()
                .HasFilter("[DeletedAt] IS NULL AND [UrlHash] IS NOT NULL")
                .HasDatabaseName("UX_Offers_User_UrlHash");
            offer.HasIndex(o => new { o.UserId, o.Source, o.SourceExternalId })
                .IsUnique()
                .HasFilter("[DeletedAt] IS NULL AND [SourceExternalId] IS NOT NULL")
                .HasDatabaseName("UX_Offers_User_Source_ExternalId");
            offer.HasIndex(o => new { o.UserId, o.StageId, o.UpdatedAt });
            offer.HasIndex(o => new { o.UserId, o.AppliedAt });
            offer.HasIndex(o => new { o.UserId, o.CompanyKey });
            offer.HasIndex(o => new { o.UserId, o.RowVersion });
        });

        modelBuilder.Entity<OfferStageHistory>(history =>
        {
            history.ToTable("OfferStageHistory");
            history.Property(h => h.FromStageId).HasConversion<byte?>();
            history.Property(h => h.ToStageId).HasConversion<byte>();
            history.Property(h => h.Source).HasConversion<byte>();
            history.Property(h => h.Note).HasMaxLength(1000);
            history.HasOne<Offer>().WithMany().HasForeignKey(h => h.OfferId).OnDelete(DeleteBehavior.Cascade);
            history.HasIndex(h => new { h.OfferId, h.ChangedAt });
            history.HasIndex(h => new { h.UserId, h.RowVersion });
        });

        modelBuilder.Entity<OfferFolder>(folder =>
        {
            folder.Property(f => f.Name).HasMaxLength(120);
            folder.Property(f => f.Kind).HasConversion<byte>();
            folder.HasOne<Offer>().WithMany().HasForeignKey(f => f.OfferId).OnDelete(DeleteBehavior.Cascade);
            folder.HasOne<OfferFolder>().WithMany().HasForeignKey(f => f.ParentId).OnDelete(DeleteBehavior.NoAction);
            folder.HasIndex(f => new { f.OfferId, f.SortOrder });
            folder.HasIndex(f => new { f.UserId, f.RowVersion });
        });

        modelBuilder.Entity<OfferReminder>(reminder =>
        {
            reminder.ToTable("OfferReminders");
            reminder.Property(r => r.Text).HasMaxLength(OfferReminder.MaxTextLength);
            reminder.Property(r => r.Source).HasConversion<byte>();
            reminder.HasOne<Offer>().WithMany().HasForeignKey(r => r.OfferId).OnDelete(DeleteBehavior.Cascade);
            reminder.HasIndex(r => new { r.OfferId, r.DueAt }).HasFilter("[DeletedAt] IS NULL");
            reminder.HasIndex(r => new { r.UserId, r.DueAt }).HasFilter("[DeletedAt] IS NULL AND [DoneAt] IS NULL");
            reminder.HasIndex(r => new { r.UserId, r.RowVersion });
        });

        base.OnModelCreating(modelBuilder);
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the API.</summary>
public sealed class OffersDbContextFactory : IDesignTimeDbContextFactory<OffersDbContext>
{
    public OffersDbContext CreateDbContext(string[] args) =>
        new(DesignTime.Options<OffersDbContext>(OffersDbContext.SchemaName), DesignTime.User);
}
