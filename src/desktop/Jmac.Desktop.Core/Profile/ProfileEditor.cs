namespace Jmac.Desktop.Core.Profile;

/// <summary>
/// What saving an entry came to: <see cref="Saved"/>, or what is on the server instead of the version the user started from
/// (<see cref="Theirs"/> is null when it was deleted there).
/// </summary>
public sealed record EntryOutcome(ProfileEntry? Saved, ProfileEntry? Theirs)
{
    public bool IsConflict => Saved is null;
}

/// <summary>What saving the skills came to: the list as saved, or the list now on the server.</summary>
public sealed record SkillsOutcome(IReadOnlyList<EditableSkill>? Saved, IReadOnlyList<EditableSkill>? Theirs)
{
    public bool IsConflict => Saved is null;
}

/// <summary>
/// Changes the profile library without overwriting what was changed in the web app meanwhile: the library is read again right
/// before every change and compared with the version the user started from. (The API has no versions for profile entries;
/// what remains is a change made in the moment between reading and saving.)
/// </summary>
public sealed class ProfileEditor(IProfileEditClient client)
{
    public Task<EditableProfile> GetAsync(CancellationToken cancellationToken) => client.GetAsync(cancellationToken);

    public Task<IReadOnlyList<CatalogSkill>> SearchSkillsAsync(string query, CancellationToken cancellationToken) =>
        client.SearchSkillsAsync(query, cancellationToken);

    /// <summary>Saves an entry made from <paramref name="original"/> (null for a new one).</summary>
    public async Task<EntryOutcome> SaveAsync(ProfileEntry entry, ProfileEntry? original, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var current = (await client.GetAsync(cancellationToken)).Of(entry.Kind);
        if (entry.Id is null)
        {
            var last = current.Count == 0 ? 0 : current[^1].SortOrder + 1;
            return new EntryOutcome(await client.SaveAsync(entry with { SortOrder = last }, cancellationToken), null);
        }

        var theirs = current.FirstOrDefault(other => other.Id == entry.Id);
        if (theirs is null || (original is not null && !theirs.SameContent(original) && !theirs.SameContent(entry)))
        {
            return new EntryOutcome(null, theirs);
        }

        try
        {
            // Its place may have changed elsewhere; only its content is being edited here.
            return new EntryOutcome(await client.SaveAsync(entry with { SortOrder = theirs.SortOrder }, cancellationToken), null);
        }
        catch (ProfileEntryGoneException)
        {
            return new EntryOutcome(null, null);
        }
    }

    /// <summary>Deletes an entry unless it changed since the user saw it; true when it is gone.</summary>
    public async Task<bool> DeleteAsync(ProfileEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Id is not { } id)
        {
            return true;
        }

        var theirs = (await client.GetAsync(cancellationToken)).Of(entry.Kind).FirstOrDefault(other => other.Id == id);
        if (theirs is null)
        {
            return true;
        }

        if (!theirs.SameContent(entry))
        {
            return false;
        }

        try
        {
            await client.DeleteAsync(entry.Kind, id, cancellationToken);
        }
        catch (ProfileEntryGoneException)
        {
            // Deleted elsewhere in the same moment.
        }

        return true;
    }

    /// <summary>Moves an entry one place up (-1) or down (+1) in the list as it is on the server now.</summary>
    public async Task MoveAsync(EntryKind kind, Guid id, int step, CancellationToken cancellationToken)
    {
        var list = (await client.GetAsync(cancellationToken)).Of(kind).ToList();
        var from = list.FindIndex(entry => entry.Id == id);
        var to = from + step;
        if (from < 0 || to < 0 || to >= list.Count)
        {
            return;
        }

        (list[from], list[to]) = (list[to], list[from]);
        for (var place = 0; place < list.Count; place++)
        {
            if (list[place].SortOrder == place)
            {
                continue;
            }

            try
            {
                await client.SaveAsync(list[place] with { SortOrder = place }, cancellationToken);
            }
            catch (ProfileEntryGoneException)
            {
                // Deleted elsewhere in the same moment: the others still get their places.
            }
        }
    }

    /// <summary>Replaces the skills, made from <paramref name="original"/>, unless the list changed since.</summary>
    public async Task<SkillsOutcome> SaveSkillsAsync(
        IReadOnlyList<SkillChange> skills, IReadOnlyList<EditableSkill> original, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(original);
        var theirs = (await client.GetAsync(cancellationToken)).Skills;
        return SameSkills(theirs, original)
            ? new SkillsOutcome(await client.ReplaceSkillsAsync(skills, cancellationToken), null)
            : new SkillsOutcome(null, theirs);
    }

    /// <summary>The same skills with the same values, in any order.</summary>
    public static bool SameSkills(IReadOnlyList<EditableSkill> first, IReadOnlyList<EditableSkill> second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return first.Count == second.Count && first.ToHashSet().SetEquals(second);
    }
}
