namespace Jmac.SharedKernel.Contracts;

/// <summary>A text of a CV. IsList: names separated by commas or lines (skills, technologies of a position), where short names like "Go" or "C" count too.</summary>
public sealed record TechnologyText(string Text, bool IsList = false);

/// <summary>
/// Public contract between modules: the technologies of a changed text that the current user's profile does not have, by
/// the same rules as for a tailored CV. Implemented by the AI module, consumed by the CV module.
/// </summary>
public interface IProfileTechnologies
{
    /// <summary>
    /// For each text of <paramref name="after"/>, in order: the catalogue technologies it names that neither the profile nor
    /// any text of <paramref name="before"/> has.
    /// </summary>
    Task<IReadOnlyList<IReadOnlyList<string>>> FindAddedOutsideProfileAsync(
        IReadOnlyList<TechnologyText> before, IReadOnlyList<TechnologyText> after, CancellationToken cancellationToken);
}
