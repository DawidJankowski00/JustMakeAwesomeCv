namespace Jmac.Desktop.Core.Profile;

/// <summary>The kinds of profile entries edited one at a time (the skills are one list, saved together).</summary>
public enum EntryKind
{
    Certifications,
    Educations,
    Languages,
    Projects,
    Experiences,
}

// The names match the API's JSON (enums as strings).
public enum ElementKind
{
    Feature = 0,
    Architecture = 1,
    Quality = 2,
    Deployment = 3,
    Result = 4,
}

/// <summary>A skill of the catalogue; <see cref="IsApproved"/> is false for a name the user added.</summary>
public sealed record CatalogSkill(Guid Id, string Name, string Category, bool IsApproved);

/// <summary>A skill on the user's list.</summary>
public sealed record EditableSkill(CatalogSkill Skill, byte? Level, decimal? YearsOfExperience, short? LastUsedYear, bool IsHighlighted, string? Note);

/// <summary>A skill as it is saved: from the catalogue, or a new name (<see cref="SkillId"/> is null) with its category.</summary>
public sealed record SkillChange(
    Guid? SkillId, string? Name, string? Category, byte? Level, decimal? YearsOfExperience, short? LastUsedYear, bool IsHighlighted, string? Note);

/// <summary>A bullet of a position or an element of a project; its ID stays, because tailored CVs refer to it.</summary>
public sealed record EntryItem(Guid? Id, string? TextPl, string? TextEn, ElementKind Kind);

/// <summary>
/// An entry of the profile library: its text fields by the API's names (empty ones left out), and the rows of a position or
/// a project. <see cref="Id"/> is null for one not saved yet.
/// </summary>
public sealed record ProfileEntry(
    EntryKind Kind, Guid? Id, int SortOrder, IReadOnlyDictionary<string, string> Fields, bool IsPublic, IReadOnlyList<EntryItem> Items)
{
    public string? Field(string name) => Fields.TryGetValue(name, out var value) ? value : null;

    /// <summary>The same facts, wherever the entry is in the list.</summary>
    public bool SameContent(ProfileEntry other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Kind == other.Kind && Id == other.Id && IsPublic == other.IsPublic
            && Fields.Count == other.Fields.Count && Fields.All(field => other.Field(field.Key) == field.Value)
            && Items.SequenceEqual(other.Items);
    }
}

/// <summary>The profile library as it is edited.</summary>
public sealed record EditableProfile(IReadOnlyList<EditableSkill> Skills, IReadOnlyList<ProfileEntry> Entries)
{
    /// <summary>The entries of a kind in their order.</summary>
    public IReadOnlyList<ProfileEntry> Of(EntryKind kind) => [.. Entries.Where(entry => entry.Kind == kind).OrderBy(entry => entry.SortOrder)];
}

/// <summary>The entry no longer exists (deleted in the web app, or on another device).</summary>
public sealed class ProfileEntryGoneException() : Exception("The profile entry no longer exists.");

/// <summary>The profile library through the API, for editing (it is not kept on this computer).</summary>
/// <remarks>
/// Throws <see cref="Users.ApiUnavailableException"/> (no server), <see cref="Users.ApiRejectedException"/> (a refusal) or
/// <see cref="Users.SessionExpiredException"/> (sign in again).
/// </remarks>
public interface IProfileEditClient
{
    Task<EditableProfile> GetAsync(CancellationToken cancellationToken);

    /// <summary>Skills of the catalogue by name or alias ("k8s" finds Kubernetes).</summary>
    Task<IReadOnlyList<CatalogSkill>> SearchSkillsAsync(string query, CancellationToken cancellationToken);

    /// <summary>Replaces the whole list; the answer is the list as saved (a new name may be merged into a known skill).</summary>
    Task<IReadOnlyList<EditableSkill>> ReplaceSkillsAsync(IReadOnlyList<SkillChange> skills, CancellationToken cancellationToken);

    /// <summary>Saves a new entry (no ID) or changes one.</summary>
    /// <exception cref="ProfileEntryGoneException">The entry no longer exists.</exception>
    Task<ProfileEntry> SaveAsync(ProfileEntry entry, CancellationToken cancellationToken);

    /// <exception cref="ProfileEntryGoneException">The entry no longer exists.</exception>
    Task DeleteAsync(EntryKind kind, Guid id, CancellationToken cancellationToken);
}
