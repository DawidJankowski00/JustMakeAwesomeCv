namespace Jmac.SharedKernel.Contracts;

/// <summary>
/// Public contract between modules: the current user's daily AI request quota. Implemented by the users
/// module, consumed by the AI module.
/// </summary>
public interface IAiUserQuota
{
    Task<int> GetDailyRequestQuotaAsync(CancellationToken cancellationToken);
}

/// <summary>A skill of the technology catalogue.</summary>
public sealed record CatalogSkillMatch(Guid Id, string Name);

/// <summary>
/// Public contract between modules: looks names up in the technology catalogue by name or alias ("k8s"
/// is Kubernetes), among approved skills and the current user's own. Implemented by the profile module,
/// consumed by the AI module. Unknown names are not added to the catalogue.
/// </summary>
public interface ISkillCatalog
{
    /// <summary>The matches, keyed by the name as given (names without a match are left out).</summary>
    Task<IReadOnlyDictionary<string, CatalogSkillMatch>> MatchAsync(
        IReadOnlyCollection<string> names, CancellationToken cancellationToken);

    /// <summary>
    /// The catalogue technologies named in each text (by name or alias, as whole words), e.g. to find a
    /// technology in a generated summary that the user's profile does not have. One result per text, in
    /// order; the catalogue is read once for all of them.
    /// </summary>
    Task<IReadOnlyList<IReadOnlyList<CatalogSkillMatch>>> FindInTextsAsync(
        IReadOnlyList<string> texts, CancellationToken cancellationToken);
}
