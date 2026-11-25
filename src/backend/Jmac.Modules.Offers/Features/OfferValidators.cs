using FluentValidation;
using Jmac.SharedKernel.Urls;

namespace Jmac.Modules.Offers.Features;

/// <summary>Validation rules shared by create and update requests.</summary>
public abstract class OfferFieldsValidator<T> : AbstractValidator<T>
    where T : IOfferFields
{
    protected OfferFieldsValidator()
    {
        RuleFor(r => r.Url).Must(url => OfferUrl.TryParse(url, out _)).When(r => !string.IsNullOrWhiteSpace(r.Url))
            .WithMessage("Must be an absolute http(s) URL.").MaximumLength(2048);
        RuleFor(r => r.Title).NotEmpty().MaximumLength(300);
        RuleFor(r => r.Company).NotEmpty().MaximumLength(200);
        RuleFor(r => r.Location).MaximumLength(200);
        RuleFor(r => r.WorkMode).IsInEnum();
        RuleFor(r => r.ContractTypes).MaximumLength(200);
        RuleFor(r => r.Seniority).MaximumLength(60);
        RuleFor(r => r.SalaryMin).GreaterThanOrEqualTo(0).LessThan(10_000_000);
        RuleFor(r => r.SalaryMax).GreaterThanOrEqualTo(0).LessThan(10_000_000)
            .GreaterThanOrEqualTo(r => r.SalaryMin).When(r => r.SalaryMin is not null && r.SalaryMax is not null)
            .WithMessage("Must not be lower than the minimum salary.");
        RuleFor(r => r.SalaryCurrency).Matches("^[A-Za-z]{3}$").When(r => r.SalaryCurrency is not null)
            .WithMessage("Must be a three-letter ISO 4217 code.");
        RuleFor(r => r.SalaryPeriod).IsInEnum();
        RuleFor(r => r.DescriptionText).MaximumLength(60_000);
        RuleFor(r => r.DescriptionMarkdown).MaximumLength(80_000);
        RuleFor(r => r.ApplyUrl).Must(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            .When(r => !string.IsNullOrWhiteSpace(r.ApplyUrl)).WithMessage("Must be an absolute http(s) URL.").MaximumLength(2048);
        RuleFor(r => r.CvLanguage).Must(language => language is "pl" or "en" or "PL" or "EN")
            .When(r => r.CvLanguage is not null).WithMessage("Supported languages: pl, en.");
        RuleFor(r => r.Notes).MaximumLength(20_000);
        RuleFor(r => r.Rating).InclusiveBetween((byte)1, (byte)5).When(r => r.Rating is not null);
    }
}

public sealed class CreateOfferRequestValidator : OfferFieldsValidator<CreateOfferRequest>
{
    public CreateOfferRequestValidator()
    {
        RuleFor(r => r.Stage).IsInEnum();
        RuleFor(r => r.Source).IsInEnum();
        RuleFor(r => r.Id).Must(id => id!.Value.Version == 7).When(r => r.Id is not null)
            .WithMessage("Client-generated IDs must be UUID version 7.");
        RuleFor(r => r.CvVersionNo).GreaterThan(0).When(r => r.CvVersionNo is not null);
        RuleFor(r => r.CvVersionNo).Null().When(r => r.CvId is null).WithMessage("A version needs its CV.");
    }
}

public sealed class UpdateOfferRequestValidator : OfferFieldsValidator<UpdateOfferRequest>;

public sealed class AppendNoteRequestValidator : AbstractValidator<AppendNoteRequest>
{
    /// <summary>The longest note added at once.</summary>
    public const int MaxNoteLength = 5000;

    public AppendNoteRequestValidator() => RuleFor(r => r.Text).NotEmpty().MaximumLength(MaxNoteLength).Must(text => !string.IsNullOrWhiteSpace(text));
}

public sealed class ChangeStageRequestValidator : AbstractValidator<ChangeStageRequest>
{
    public ChangeStageRequestValidator()
    {
        RuleFor(r => r.Stage).IsInEnum();
        RuleFor(r => r.Source).IsInEnum();
        RuleFor(r => r.Note).MaximumLength(1000);
    }
}
