using System.Text.Json;
using Jmac.SharedKernel.Results;

namespace Jmac.SharedKernel.Contracts;

/// <summary>
/// Public contract between modules: asks the configured AI for the profile entries written in the text of a CV
/// or LinkedIn PDF, each with the quote it comes from. Implemented by the AI module, consumed by the profile
/// module, which keeps only entries whose quote and facts are in the text. Nothing is saved here.
/// </summary>
public interface IProfileDocumentReader
{
    /// <summary>The longest document text read in one call.</summary>
    public const int MaxTextLength = 60_000;

    /// <summary>Changes with every prompt or schema change; an answer made elsewhere for another version is refused.</summary>
    string PromptVersion { get; }

    /// <summary>The prompt for a model run elsewhere (Claude Code on this computer): no model call, no quota.</summary>
    DocumentPrompt Prompt(string text);

    Task<Result<DocumentReading>> ReadAsync(string text, CancellationToken cancellationToken);
}

public sealed record DocumentPrompt(string PromptVersion, string System, string User, JsonElement Schema);

/// <summary>What the model answered, unchecked.</summary>
public sealed record DocumentReading(string? Language, IReadOnlyList<DocumentEntry> Entries, string Provider, string Model, bool Cached);

/// <summary>The kinds of entries a document can propose.</summary>
public static class DocumentEntryKinds
{
    public const string Skill = "skill";
    public const string Project = "project";
    public const string Certification = "certification";
    public const string Experience = "experience";
    public const string Education = "education";
    public const string Language = "language";

    public static readonly IReadOnlyList<string> All = [Skill, Project, Certification, Experience, Education, Language];
}

/// <summary>
/// One entry of a document as the model (or Claude through MCP) gives it. <see cref="Name"/> is the skill, project,
/// certificate or language name, the role of a position or the degree of a school; <see cref="Organization"/> is
/// the company, school or certificate issuer; <see cref="Start"/> is also a certificate's date.
/// </summary>
public sealed record DocumentEntry(
    string? Kind,
    string? Quote,
    string? Name,
    string? Organization = null,
    string? Location = null,
    string? Start = null,
    string? End = null,
    string? Level = null,
    string? Link = null,
    string? Description = null,
    string? Tech = null,
    IReadOnlyList<string>? Bullets = null);
