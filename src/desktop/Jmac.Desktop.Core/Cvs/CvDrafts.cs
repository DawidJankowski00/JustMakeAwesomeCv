namespace Jmac.Desktop.Core.Cvs;

/// <summary>A group of skills of the CV: its name and the IDs of the profile's skills in it.</summary>
public sealed record CvDraftSkillGroup(string Category, IReadOnlyList<Guid> SkillIds);

/// <summary>A position of the profile and the IDs of its bullets, in the order the CV shows them.</summary>
public sealed record CvDraftPosition(Guid ExperienceId, IReadOnlyList<Guid> BulletIds);

/// <summary>A project of the profile and the IDs of its elements, in the order the CV shows them.</summary>
public sealed record CvDraftProject(Guid ProjectId, IReadOnlyList<Guid> ElementIds);

/// <summary>
/// A CV tailored to an offer, proposed outside the app (Claude through the MCP server): only IDs of the profile library, a
/// title and a summary. The server checks it and saves it as a new CV.
/// </summary>
public sealed record CvDraftProposal(
    string? Title,
    string? Summary,
    IReadOnlyList<CvDraftSkillGroup> SkillGroups,
    IReadOnlyList<CvDraftPosition> Experiences,
    IReadOnlyList<CvDraftProject> Projects,
    IReadOnlyList<Guid> CertificationIds,
    IReadOnlyList<string> Notes,
    Guid? BaseCvId = null,
    string? Language = null);

/// <summary>A CV draft waiting for the user's review.</summary>
public sealed record CvDraft(Guid Id, Guid OfferId, Guid? BaseCvId, string Language, string Source, DateTimeOffset CreatedAt);

/// <summary>How well the profile covers the offer's skills (known only when the offer was read with the AI before).</summary>
public sealed record CvDraftMatch(int? Score, IReadOnlyList<string> Matched, IReadOnlyList<string> Missing);

/// <summary>The server refused a proposal: its code and every reason, so the one who made it can fix it.</summary>
public sealed class CvDraftRefusedException(string code, IReadOnlyList<string> reasons, string message) : Exception(message)
{
    public string Code { get; } = code;

    public IReadOnlyList<string> Reasons { get; } = reasons;
}

/// <summary>
/// A CV that was saved as generated: a new one, never over another. For an offer it also says how well the profile covers
/// the offer, when that is known, and whether the offer goes with this CV now.
/// </summary>
public sealed record GeneratedCv(
    Guid Id, string Name, string Language, DateTimeOffset CreatedAt, CvDraftMatch? Match = null, bool? ChosenForOffer = null);

/// <summary>Complete CVs made of chosen profile facts, in the user's account.</summary>
public interface IGeneratedCvClient
{
    /// <summary>Checks the choice and saves it as a new CV, of the offer when one is given.</summary>
    /// <param name="offerId">The offer the CV is for; it is chosen there unless the user chose another CV before.</param>
    /// <param name="proposal">The chosen facts; its notes are not kept.</param>
    /// <param name="name">The CV's name; null lets the server make one of the headline and the date.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="CvDraftRefusedException">The choice names unknown facts, is empty or too long, or names technologies outside the profile.</exception>
    /// <exception cref="Users.ApiRejectedException">Another refusal (e.g. no base CV, the offer is not in the account, or too many CVs within an hour).</exception>
    /// <exception cref="Users.ApiUnavailableException">The API could not be reached.</exception>
    /// <exception cref="Users.SessionExpiredException">The session is no longer valid.</exception>
    Task<GeneratedCv> GenerateAsync(Guid? offerId, CvDraftProposal proposal, string? name, CancellationToken cancellationToken);
}

/// <summary>CV drafts in the user's account (made by earlier versions of the MCP server).</summary>
public interface ICvDraftClient
{
    /// <summary>The drafts waiting for the offer, newest first.</summary>
    Task<IReadOnlyList<CvDraft>> GetAsync(Guid offerId, CancellationToken cancellationToken);
}
