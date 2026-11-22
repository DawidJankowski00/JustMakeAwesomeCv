using System.Globalization;
using Jmac.Desktop.Core.Resources;

namespace Jmac.Desktop.Core.Offers;

/// <summary>How offer values read in the interface (current culture).</summary>
public static class OfferFormat
{
    public static string WorkMode(WorkMode mode) => Texts.Get($"workMode.{mode}");

    /// <summary>"12 000 – 18 000 PLN / month", one amount when min = max, null without a salary.</summary>
    public static string? Salary(OfferSummary offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        if (offer.SalaryMin is null && offer.SalaryMax is null)
        {
            return null;
        }

        var culture = CultureInfo.CurrentCulture;
        string Amount(decimal value) => value.ToString("#,0.##", culture);
        var range = (offer.SalaryMin, offer.SalaryMax) switch
        {
            ({ } min, { } max) when min == max => Amount(min),
            ({ } min, { } max) => $"{Amount(min)} – {Amount(max)}",
            ({ } min, null) => Texts.Format("salary.from", Amount(min)),
            (null, { } max) => Texts.Format("salary.upTo", Amount(max)),
            _ => string.Empty,
        };
        var currency = offer.SalaryCurrency is { Length: > 0 } code ? $" {code}" : string.Empty;
        var period = offer.SalaryPeriod is { } p ? $" / {Texts.Get($"salaryPeriod.{p}")}" : string.Empty;
        return range + currency + period;
    }

    public static string Date(DateTimeOffset value) => value.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);
}
