using System.Text.Json;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Identity.Domain;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;

namespace Jmac.Modules.Identity.Persistence;

public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options, ICurrentUser currentUser)
    : ModuleDbContext(options, currentUser)
{
    public const string SchemaName = "users";

    public override string Schema => SchemaName;

    public DbSet<User> Users => Set<User>();

    public DbSet<UserSettings> UserSettings => Set<UserSettings>();

    public DbSet<LocalClient> LocalClients => Set<LocalClient>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<User>(user =>
        {
            user.HasIndex(u => u.ExternalSubjectId).IsUnique();
            user.Property(u => u.ExternalSubjectId).HasMaxLength(128);
            user.Property(u => u.Email).HasMaxLength(320);
            user.Property(u => u.DisplayName).HasMaxLength(200);
            user.Property(u => u.PreferredLanguage).HasMaxLength(2).IsUnicode(false);
        });

        modelBuilder.Entity<UserSettings>(settings =>
        {
            settings.Property(s => s.DefaultCvLanguage).HasMaxLength(2).IsUnicode(false);
            settings.Property(s => s.DefaultTemplate).HasMaxLength(50).IsUnicode(false);
            settings.Property(s => s.Theme).HasConversion<byte>();
            settings.Property<List<string>>("_folderTemplate")
                .HasColumnName("FolderTemplateJson")
                .HasMaxLength(2000)
                .HasConversion(
                    value => JsonSerializer.Serialize(value, JsonSerializerOptions.Default),
                    json => JsonSerializer.Deserialize<List<string>>(json, JsonSerializerOptions.Default) ?? new List<string>(),
                    new ValueComparer<List<string>>(
                        (left, right) => left!.SequenceEqual(right!),
                        value => value.Aggregate(0, (hash, item) => HashCode.Combine(hash, item.GetHashCode(StringComparison.Ordinal))),
                        value => value.ToList()));
        });

        modelBuilder.Entity<LocalClient>(client =>
        {
            client.Property(c => c.Kind).HasConversion<byte>();
            client.Property(c => c.Name).HasMaxLength(LocalClient.MaxNameLength);
            client.Property(c => c.Origin).HasMaxLength(LocalClient.MaxOriginLength);
            client.HasIndex(c => c.RevokedAt);
        });

        base.OnModelCreating(modelBuilder);
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the API.</summary>
public sealed class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args) =>
        new(DesignTime.Options<IdentityDbContext>(IdentityDbContext.SchemaName), DesignTime.User);
}
