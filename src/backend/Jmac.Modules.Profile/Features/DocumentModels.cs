using FluentValidation;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Profile.Features;

/// <summary>The text layer of a PDF the user gave.</summary>
public sealed record DocumentTextResponse(string Text, int Pages);

/// <summary>The server's AI reads the document and makes proposals.</summary>
public sealed record ProposeFromDocumentRequest(string Source, string Text);

/// <summary>Entries read elsewhere (Claude Code in the desktop app, or Claude through MCP), checked by the same rules.</summary>
public sealed record ProposeFromEntriesRequest(
    string Source,
    string Text,
    IReadOnlyList<DocumentEntry> Entries,
    string? Language = null,
    string? PromptVersion = null,
    bool AutoSave = true);

public sealed record DocumentPromptRequest(string Source, string Text);

public sealed record ExperienceBulletPayload(string? TextPl, string? TextEn);

public sealed record ExperienceProposalPayload(
    string Role,
    string Company,
    string? Location,
    string? Start,
    string? End,
    string? Tech,
    IReadOnlyList<ExperienceBulletPayload> Bullets);

public sealed record CertificationProposalPayload(string Name, string? Issuer, string? Date, string? CredentialUrl);

public sealed record EducationProposalPayload(string Degree, string? School, string? Start, string? End, string? Location, string? Description);

public sealed record LanguageProposalPayload(string Name, string? Level);

/// <summary>An entry the server did not use, and why (<c>quote_not_in_text</c>, <c>name_not_in_text</c>, <c>other_person</c>, ...).</summary>
public sealed record RefusedEntry(string? Kind, string? Name, string Reason);

public sealed record ProposeFromDocumentResponse(
    string Source,
    string Language,
    IReadOnlyList<ProfileProposalResponse> Created,
    IReadOnlyList<ProfileProposalResponse> AutoSaved,
    int SkippedIdentical,
    int SkippedPending,
    IReadOnlyList<RefusedEntry> Refused,
    IReadOnlyList<string> UnknownSkills,
    IReadOnlyList<string> Notices);

public static class DocumentLimits
{
    public const int MaxFileBytes = 5 * 1024 * 1024;
    public const int MaxPages = 20;
    public const int MaxSourceLength = 200;
    public const int MaxEntries = 150;
    public const int MinLetters = 40;
}

public sealed class ProposeFromDocumentRequestValidator : AbstractValidator<ProposeFromDocumentRequest>
{
    public ProposeFromDocumentRequestValidator()
    {
        RuleFor(r => r.Source).NotEmpty().MaximumLength(DocumentLimits.MaxSourceLength);
        RuleFor(r => r.Text).NotEmpty().MaximumLength(IProfileDocumentReader.MaxTextLength);
    }
}

public sealed class DocumentPromptRequestValidator : AbstractValidator<DocumentPromptRequest>
{
    public DocumentPromptRequestValidator()
    {
        RuleFor(r => r.Source).NotEmpty().MaximumLength(DocumentLimits.MaxSourceLength);
        RuleFor(r => r.Text).NotEmpty().MaximumLength(IProfileDocumentReader.MaxTextLength);
    }
}

public sealed class ProposeFromEntriesRequestValidator : AbstractValidator<ProposeFromEntriesRequest>
{
    public ProposeFromEntriesRequestValidator()
    {
        RuleFor(r => r.Source).NotEmpty().MaximumLength(DocumentLimits.MaxSourceLength);
        RuleFor(r => r.Text).NotEmpty().MaximumLength(IProfileDocumentReader.MaxTextLength);
        RuleFor(r => r.Entries).NotNull().Must(e => e.Count <= DocumentLimits.MaxEntries)
            .WithMessage($"At most {DocumentLimits.MaxEntries} entries.");
        RuleFor(r => r.Language).Must(l => l is null or "pl" or "en").WithMessage("Language must be \"pl\" or \"en\".");
        RuleFor(r => r.PromptVersion).MaximumLength(100);
    }
}
