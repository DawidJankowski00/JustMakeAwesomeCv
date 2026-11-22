using System.ComponentModel;
using System.Text.Json;
using FluentValidation;

namespace Jmac.Modules.Ai.Features;

/// <summary>Offer text to read (pasted by the user or read from the page by the extension).</summary>
/// <param name="Text">The offer content as plain text.</param>
/// <param name="Url">The offer's address, as context only: the server never fetches it.</param>
public sealed record ExtractOfferRequest(string Text, string? Url = null);

public enum ExtractedWorkMode
{
    Unknown,
    Remote,
    Hybrid,
    OnSite,
}

public enum ExtractedSalaryPeriod
{
    Month,
    Hour,
    Day,
    Year,
}

/// <summary>A skill named in the offer, with its catalogue entry when one matches.</summary>
public sealed record ExtractedSkill(string Name, Guid? SkillId, string? CatalogName);

/// <summary>Where the result came from.</summary>
public sealed record ExtractionSource(string Provider, string Model, string PromptVersion, bool Cached);

/// <summary>
/// The extraction prompt for an offer, for a model run elsewhere (the desktop app's local provider): the same instructions,
/// offer block and answer schema as the server's own call, and the version its answer is checked against.
/// </summary>
public sealed record ExtractionPrompt(string PromptVersion, string System, string User, JsonElement Schema);

/// <summary>An answer to <see cref="ExtractionPrompt"/> made elsewhere, checked and cleaned with the server's rules.</summary>
/// <param name="Output">The model's answer in the extraction schema.</param>
/// <param name="Provider">Who made it: "claude-code" (the user's Claude Code on their computer).</param>
/// <param name="Model">The model, when the provider says.</param>
/// <param name="PromptVersion">The prompt version it answered; another version is refused (the schema may differ).</param>
public sealed record ValidateExtractionRequest(ExtractionOutput Output, string Provider, string? Model, string PromptVersion);

public sealed class ValidateExtractionRequestValidator : AbstractValidator<ValidateExtractionRequest>
{
    /// <summary>The providers whose answers are taken (others are added with their tests).</summary>
    public static readonly IReadOnlyList<string> Providers = ["claude-code"];

    public ValidateExtractionRequestValidator()
    {
        RuleFor(r => r.Output).NotNull().SetValidator(new ExternalOutputValidator());
        RuleFor(r => r.Provider).Must(p => Providers.Contains(p)).WithMessage("Unknown provider.");
        RuleFor(r => r.Model).MaximumLength(100);
        RuleFor(r => r.PromptVersion).NotEmpty().MaximumLength(100);
    }
}

/// <summary>
/// Bounds of an answer made elsewhere (the client sends it, unlike the server's own model call): cleaning keeps far less
/// (50 skills, 10 duties, short values), so anything above these limits is refused before it is cleaned.
/// </summary>
public sealed class ExternalOutputValidator : AbstractValidator<ExtractionOutput>
{
    public const int MaxItems = 100;

    public const int MaxValueLength = 2_000;

    public ExternalOutputValidator()
    {
        RuleFor(o => o.Title).MaximumLength(MaxValueLength);
        RuleFor(o => o.Company).MaximumLength(MaxValueLength);
        RuleFor(o => o.Location).MaximumLength(MaxValueLength);
        RuleFor(o => o.Seniority).MaximumLength(MaxValueLength);
        RuleFor(o => o.Language).MaximumLength(MaxValueLength);
        RuleFor(o => o.Salary!.Currency).MaximumLength(MaxValueLength).When(o => o.Salary is not null);
        RuleFor(o => o.ContractTypes).Must(Bounded).WithMessage(TooMany);
        RuleFor(o => o.RequiredSkills).Must(Bounded).WithMessage(TooMany);
        RuleFor(o => o.NiceToHaveSkills).Must(Bounded).WithMessage(TooMany);
        RuleFor(o => o.Responsibilities).Must(Bounded).WithMessage(TooMany);
    }

    private static string TooMany => $"At most {MaxItems} values of at most {MaxValueLength} characters.";

    private static bool Bounded(IReadOnlyList<string>? values) =>
        values is null || (values.Count <= MaxItems && values.All(v => v is null || v.Length <= MaxValueLength));
}

/// <summary>The offer fields read from the text; anything the offer does not state is null or empty.</summary>
public sealed record OfferExtractionResponse(
    string? Title,
    string? Company,
    string? Location,
    ExtractedWorkMode WorkMode,
    string? Seniority,
    string? ContractTypes,
    decimal? SalaryMin,
    decimal? SalaryMax,
    string? SalaryCurrency,
    ExtractedSalaryPeriod? SalaryPeriod,
    bool? SalaryIsGross,
    IReadOnlyList<ExtractedSkill> RequiredSkills,
    IReadOnlyList<ExtractedSkill> NiceToHaveSkills,
    IReadOnlyList<string> Responsibilities,
    string? Language,
    ExtractionSource Source);

/// <summary>Today's AI usage of the current user and the availability of each feature.</summary>
public sealed record AiUsageResponse(
    bool Enabled, DateOnly Day, DateTimeOffset ResetsAt, int Used, int Limit, IReadOnlyList<AiFeatureStatus> Features);

// The summary stays on one line: the OpenAPI document copies it, and a line break would differ between
// the Windows and Linux builds (CI checks that the committed document is current).

/// <summary>Whether a feature can be used now; if not, the error code in <c>Reason</c> and when it is expected back.</summary>
public sealed record AiFeatureStatus(string Feature, bool Available, string? Reason, DateTimeOffset? AvailableAt);

/// <summary>The JSON object the model is asked for (its schema is sent with the request).</summary>
[Description("Structured data of one job offer.")]
public sealed record ExtractionOutput(
    [property: Description("Position title as written, or null.")] string? Title,
    [property: Description("Employer name, or null.")] string? Company,
    [property: Description("Location as written, or null.")] string? Location,
    [property: Description("Work mode stated by the offer.")] ExtractedWorkMode? WorkMode,
    [property: Description("Seniority level as written, or null.")] string? Seniority,
    [property: Description("Contract forms offered.")] IReadOnlyList<string>? ContractTypes,
    [property: Description("Salary range, or null when the offer gives none.")] ExtractedSalary? Salary,
    [property: Description("Required technologies, tools and methods, one short name each.")] IReadOnlyList<string>? RequiredSkills,
    [property: Description("Optional technologies (nice to have).")] IReadOnlyList<string>? NiceToHaveSkills,
    [property: Description("Main duties, one short sentence each, at most 10.")] IReadOnlyList<string>? Responsibilities,
    [property: Description("ISO 639-1 code of the offer's language.")] string? Language);

public sealed record ExtractedSalary(
    [property: Description("Lowest amount, a number.")] decimal? Min,
    [property: Description("Highest amount, a number.")] decimal? Max,
    [property: Description("ISO 4217 currency code.")] string? Currency,
    [property: Description("Pay period.")] ExtractedSalaryPeriod? Period,
    [property: Description("True for gross, false for net, null when not stated.")] bool? IsGross);

public sealed class ExtractOfferRequestValidator : AbstractValidator<ExtractOfferRequest>
{
    /// <summary>The same limit as an offer's description.</summary>
    public const int MaxTextLength = 60_000;

    public ExtractOfferRequestValidator()
    {
        RuleFor(r => r.Text).NotEmpty().MaximumLength(MaxTextLength);
        RuleFor(r => r.Url).MaximumLength(2048)
            .Must(IsHttpUrl).When(r => !string.IsNullOrWhiteSpace(r.Url)).WithMessage("Must be an absolute http(s) URL.");
    }

    /// <summary>
    /// An absolute http(s) address without spaces, control characters or markup characters: the address
    /// goes into the prompt next to the offer, so it must not be able to close the offer block.
    /// </summary>
    internal static bool IsHttpUrl(string? url) =>
        url is not null
        && !url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '<' or '>' or '"')
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
