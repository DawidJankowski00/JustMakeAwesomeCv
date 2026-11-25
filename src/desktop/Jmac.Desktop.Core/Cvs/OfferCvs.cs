using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Resources;

namespace Jmac.Desktop.Core.Cvs;

/// <summary>A saved CV an offer can go with, as a list shows it; no <see cref="Cv"/>: none.</summary>
public sealed record OfferCvChoice(OfferCv? Cv, string Text)
{
    public override string ToString() => Text;
}

/// <summary>The saved CVs an offer can go with.</summary>
public static class OfferCvs
{
    /// <summary>The CVs made for the offer first, then the main CV in its CV language; the rest as the API lists them.</summary>
    public static IReadOnlyList<OfferCvChoice> Choices(IEnumerable<CvSummary> cvs, Guid? offerId, string? cvLanguage) =>
        [.. cvs
            .OrderByDescending(cv => ForOffer(cv, offerId))
            .ThenByDescending(cv => cv.IsMain && cv.Language == cvLanguage)
            .Select(cv => new OfferCvChoice(
                new OfferCv(cv.Id, cv.CurrentVersionNo, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{cv.Name} v{cv.CurrentVersionNo}")),
                Texts.Format(ForOffer(cv, offerId) ? "offerCv.optionForOffer" : "offerCv.option", cv.Name, cv.CurrentVersionNo, cv.Language.ToUpperInvariant())))];

    private static bool ForOffer(CvSummary cv, Guid? offerId) => offerId is not null && cv.SourceOfferId == offerId;
}
