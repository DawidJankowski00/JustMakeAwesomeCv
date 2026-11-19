using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Cv.Domain;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Jmac.Modules.Cv.Persistence;

public sealed class CvDbContext(DbContextOptions<CvDbContext> options, ICurrentUser currentUser)
    : ModuleDbContext(options, currentUser)
{
    public const string SchemaName = "cv";

    public override string Schema => SchemaName;

    public DbSet<CvDocument> Documents => Set<CvDocument>();

    public DbSet<CvDocumentVersion> Versions => Set<CvDocumentVersion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<CvDocument>(document =>
        {
            document.ToTable("CvDocuments");
            document.Property(d => d.Name).HasMaxLength(200);
            document.Property(d => d.Language).HasMaxLength(2).IsUnicode(false);
            document.Property(d => d.TemplateId).HasMaxLength(50).IsUnicode(false);
            document.HasIndex(d => new { d.UserId, d.Language })
                .IsUnique()
                .HasFilter("[IsMaster] = 1 AND [DeletedAt] IS NULL")
                .HasDatabaseName("UX_CvDocuments_User_MasterLanguage");
            document.HasIndex(d => new { d.UserId, d.UpdatedAt });
        });

        modelBuilder.Entity<CvDocumentVersion>(version =>
        {
            version.ToTable("CvDocumentVersions");
            version.Property(v => v.Content).HasColumnType("nvarchar(max)");
            version.Property(v => v.PdfBlobKey).HasMaxLength(300);
            version.Property(v => v.CreatedBy).HasConversion<byte>();
            version.Property(v => v.ChangeNote).HasMaxLength(500);
            version.HasOne<CvDocument>().WithMany().HasForeignKey(v => v.CvDocumentId).OnDelete(DeleteBehavior.Cascade);
            version.HasIndex(v => new { v.CvDocumentId, v.VersionNo }).IsUnique();
        });

        base.OnModelCreating(modelBuilder);
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the API.</summary>
public sealed class CvDbContextFactory : IDesignTimeDbContextFactory<CvDbContext>
{
    public CvDbContext CreateDbContext(string[] args) =>
        new(DesignTime.Options<CvDbContext>(CvDbContext.SchemaName), DesignTime.User);
}
