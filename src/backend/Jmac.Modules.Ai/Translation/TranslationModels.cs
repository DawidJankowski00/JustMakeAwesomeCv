using System.ComponentModel;
using FluentValidation;
using Jmac.Modules.Ai.Features;

namespace Jmac.Modules.Ai.Translation;

/// <summary>A text of a profile entry to propose in the other language.</summary>
/// <param name="Key">The caller's name for the text (e.g. an entry ID and field), given back with its translation.</param>
/// <param name="From">The language of <paramref name="Text"/>: pl or en; the translation is in the other one.</param>
/// <param name="Text">The text as the user wrote it.</param>
public sealed record TranslateText(string Key, string From, string Text);

/// <summary>The texts to translate at once (one entry, or every entry missing a language).</summary>
public sealed record TranslateRequest(IReadOnlyList<TranslateText> Texts);

/// <summary>
/// The proposal for one text. <see cref="Text"/> is null when it was not used: the model gave none, or it does not keep
/// every number, technology and name of the source (<see cref="Missing"/>) or adds one (<see cref="Added"/>).
/// </summary>
public sealed record TranslatedText(string Key, string To, string? Text, IReadOnlyList<string> Missing, IReadOnlyList<string> Added);

/// <summary>The proposals, in the order of the request; nothing is saved.</summary>
public sealed record TranslationResponse(IReadOnlyList<TranslatedText> Texts, ExtractionSource Source);

[Description("Translations of the texts, each into the language given by its \"to\".")]
public sealed record TranslationOutput(
    [property: Description("One translation per text, with the text's key.")] IReadOnlyList<TranslationOutputText?>? Texts);

public sealed record TranslationOutputText(
    [property: Description("The key of the text, as given.")] string? Key,
    [property: Description("The translation: the same facts, plain text.")] string? Text);

/// <summary>An answer to the translation prompt made elsewhere (Claude Code), checked with the server's rules.</summary>
public sealed record ValidateTranslationRequest(TranslateRequest Request, TranslationOutput Output, string Provider, string? Model, string PromptVersion);

public sealed class TranslateRequestValidator : AbstractValidator<TranslateRequest>
{
    public const int MaxTexts = 40;
    public const int MaxKeyLength = 100;

    /// <summary>The longest text of a profile entry (a project's description).</summary>
    public const int MaxTextLength = 2000;

    /// <summary>All texts together, so one request stays within one model answer.</summary>
    public const int MaxTotalLength = 20_000;

    public TranslateRequestValidator()
    {
        RuleFor(r => r.Texts).NotEmpty()
            .Must(t => t is null || t.Count <= MaxTexts).WithMessage($"At most {MaxTexts} texts.")
            .Must(t => t is null || t.Where(x => x is not null).Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() == t.Count)
            .WithMessage("Every text needs its own key.")
            .Must(t => t is null || t.Sum(x => x?.Text?.Length ?? 0) <= MaxTotalLength).WithMessage($"At most {MaxTotalLength} characters together.");
        RuleForEach(r => r.Texts).NotNull().ChildRules(text =>
        {
            text.RuleFor(t => t.Key).NotEmpty().MaximumLength(MaxKeyLength);
            text.RuleFor(t => t.From).Must(from => from is "pl" or "en").WithMessage("from must be pl or en.");
            text.RuleFor(t => t.Text).NotEmpty().MaximumLength(MaxTextLength);
        });
    }
}

public sealed class ValidateTranslationRequestValidator : AbstractValidator<ValidateTranslationRequest>
{
    public ValidateTranslationRequestValidator()
    {
        RuleFor(r => r.Request).NotNull().SetValidator(new TranslateRequestValidator());
        RuleFor(r => r.Output).NotNull();
        RuleFor(r => r.Output.Texts)
            .Must(t => t is null || (t.Count <= TranslateRequestValidator.MaxTexts
                && t.All(x => x is null || ((x.Key?.Length ?? 0) <= TranslateRequestValidator.MaxKeyLength && (x.Text?.Length ?? 0) <= ExternalOutputValidator.MaxValueLength))))
            .When(r => r.Output is not null)
            .WithMessage($"At most {TranslateRequestValidator.MaxTexts} texts of at most {ExternalOutputValidator.MaxValueLength} characters.");
        RuleFor(r => r.Provider).Must(p => ValidateExtractionRequestValidator.Providers.Contains(p)).WithMessage("Unknown provider.");
        RuleFor(r => r.Model).MaximumLength(100);
        RuleFor(r => r.PromptVersion).NotEmpty().MaximumLength(100);
    }
}
