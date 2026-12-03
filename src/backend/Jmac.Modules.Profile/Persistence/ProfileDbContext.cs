using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Profile.Domain;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Jmac.Modules.Profile.Persistence;

public sealed class ProfileDbContext(DbContextOptions<ProfileDbContext> options, ICurrentUser currentUser)
    : ModuleDbContext(options, currentUser)
{
    public const string SchemaName = "profile";

    public override string Schema => SchemaName;

    public DbSet<Skill> Skills => Set<Skill>();

    public DbSet<SkillAlias> SkillAliases => Set<SkillAlias>();

    public DbSet<UserSkill> UserSkills => Set<UserSkill>();

    public DbSet<Experience> Experiences => Set<Experience>();

    public DbSet<ExperienceBullet> ExperienceBullets => Set<ExperienceBullet>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<ProjectElement> ProjectElements => Set<ProjectElement>();

    public DbSet<Certification> Certifications => Set<Certification>();

    public DbSet<Education> Educations => Set<Education>();

    public DbSet<SpokenLanguage> Languages => Set<SpokenLanguage>();

    public DbSet<ProfileProposal> Proposals => Set<ProfileProposal>();

    public DbSet<ProposalSettings> ProposalSettings => Set<ProposalSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<Skill>(skill =>
        {
            skill.Property(s => s.Id).ValueGeneratedNever();
            skill.Property(s => s.Slug).HasMaxLength(100).IsUnicode(false);
            skill.Property(s => s.Name).HasMaxLength(100);
            skill.Property(s => s.Category).HasMaxLength(20).IsUnicode(false);
            skill.HasIndex(s => s.Slug).IsUnique();
            skill.HasData(SkillCatalogSeed.Skills);
        });

        modelBuilder.Entity<SkillAlias>(alias =>
        {
            alias.HasKey(a => a.Alias);
            alias.Property(a => a.Alias).HasMaxLength(100);
            alias.HasOne<Skill>().WithMany().HasForeignKey(a => a.SkillId).OnDelete(DeleteBehavior.Cascade);
            alias.HasData(SkillCatalogSeed.Aliases);
        });

        modelBuilder.Entity<UserSkill>(userSkill =>
        {
            userSkill.HasOne<Skill>().WithMany().HasForeignKey(s => s.SkillId).OnDelete(DeleteBehavior.Restrict);
            userSkill.HasIndex(s => new { s.UserId, s.SkillId }).IsUnique();
            userSkill.Property(s => s.YearsOfExperience).HasPrecision(4, 1);
            userSkill.Property(s => s.Note).HasMaxLength(300);
        });

        modelBuilder.Entity<Experience>(experience =>
        {
            experience.Property(e => e.Role).HasMaxLength(200);
            experience.Property(e => e.Company).HasMaxLength(300);
            experience.Property(e => e.Start).HasMaxLength(40);
            experience.Property(e => e.End).HasMaxLength(40);
            experience.Property(e => e.Summary).HasMaxLength(2000);
            experience.Property(e => e.Tech).HasMaxLength(1000);
        });

        modelBuilder.Entity<ExperienceBullet>(bullet =>
        {
            bullet.Property(b => b.TextPl).HasMaxLength(1000);
            bullet.Property(b => b.TextEn).HasMaxLength(1000);
            bullet.HasOne<Experience>().WithMany().HasForeignKey(b => b.ExperienceId).OnDelete(DeleteBehavior.Cascade);
            bullet.HasIndex(b => new { b.ExperienceId, b.SortOrder });
        });

        modelBuilder.Entity<Project>(project =>
        {
            project.Property(p => p.Name).HasMaxLength(200);
            project.Property(p => p.Link).HasMaxLength(500);
            project.Property(p => p.DescriptionPl).HasMaxLength(2000);
            project.Property(p => p.DescriptionEn).HasMaxLength(2000);
            project.Property(p => p.Tech).HasMaxLength(1000);
        });

        modelBuilder.Entity<ProjectElement>(element =>
        {
            element.Property(e => e.TextPl).HasMaxLength(1000);
            element.Property(e => e.TextEn).HasMaxLength(1000);
            element.Property(e => e.Kind).HasConversion<byte>();
            element.HasOne<Project>().WithMany().HasForeignKey(e => e.ProjectId).OnDelete(DeleteBehavior.Cascade);
            element.HasIndex(e => new { e.ProjectId, e.SortOrder });
        });

        modelBuilder.Entity<Certification>(certification =>
        {
            certification.Property(c => c.Name).HasMaxLength(300);
            certification.Property(c => c.Issuer).HasMaxLength(200);
            certification.Property(c => c.Date).HasMaxLength(40);
            certification.Property(c => c.CredentialUrl).HasMaxLength(500);
        });

        modelBuilder.Entity<Education>(education =>
        {
            education.Property(e => e.Degree).HasMaxLength(300);
            education.Property(e => e.School).HasMaxLength(300);
            education.Property(e => e.Start).HasMaxLength(40);
            education.Property(e => e.End).HasMaxLength(40);
            education.Property(e => e.Description).HasMaxLength(2000);
        });

        modelBuilder.Entity<SpokenLanguage>(language =>
        {
            language.ToTable("Languages");
            language.Property(l => l.Name).HasMaxLength(100);
            language.Property(l => l.Level).HasMaxLength(40);
        });

        modelBuilder.Entity<ProfileProposal>(proposal =>
        {
            proposal.ToTable("Proposals");
            proposal.Property(p => p.Kind).HasConversion<byte>();
            proposal.Property(p => p.Status).HasConversion<byte>();
            proposal.Property(p => p.Match).HasConversion<byte>();
            proposal.Property(p => p.MatchedEntryName).HasMaxLength(200);
            proposal.Property(p => p.SourceKind).HasMaxLength(40).IsUnicode(false);
            proposal.Property(p => p.SourceLabel).HasMaxLength(200);
            proposal.Property(p => p.SourceUrl).HasMaxLength(500);
            proposal.Property(p => p.Title).HasMaxLength(200);
            proposal.Property(p => p.Evidence).HasMaxLength(2000);
            proposal.Property(p => p.DedupKey).HasMaxLength(250);
            proposal.HasIndex(p => new { p.UserId, p.Status, p.CreatedAt });
            proposal.HasIndex(p => new { p.UserId, p.Status, p.DedupKey });
        });

        modelBuilder.Entity<ProposalSettings>(settings =>
        {
            settings.ToTable("ProposalSettings");
            settings.Property(s => s.GitHubAccount).HasMaxLength(40).IsUnicode(false);
            settings.HasIndex(s => s.UserId).IsUnique();
        });

        base.OnModelCreating(modelBuilder);
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the API.</summary>
public sealed class ProfileDbContextFactory : IDesignTimeDbContextFactory<ProfileDbContext>
{
    public ProfileDbContext CreateDbContext(string[] args) =>
        new(DesignTime.Options<ProfileDbContext>(ProfileDbContext.SchemaName), DesignTime.User);
}
