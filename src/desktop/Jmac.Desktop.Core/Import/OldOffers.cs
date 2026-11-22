using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Jmac.Desktop.Core.Offers;

namespace Jmac.Desktop.Core.Import;

/// <summary>An offer read from a folder of the old app (Offers_administrator), ready to import; <see cref="Warnings"/> are text keys.</summary>
public sealed record OldOffer(
    string FolderName,
    string Title,
    string Company,
    string? Location,
    WorkMode WorkMode,
    string? Url,
    StageId Stage,
    DateTimeOffset AppliedAt,
    string? Description,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Reads the <c>info.txt</c> of an old offer folder. Two formats are known: the one the old app writes
/// (<c>Nazwa:</c>, <c>Status:</c>, <c>Link:</c>, <c>CV:</c>, <c>Dodano:</c>, then <c>--- Treść oferty ---</c>) and the
/// hand-written one (<c>Firma:</c>, <c>Stanowisko:</c>, <c>Lokalizacja:</c>, <c>Tryb:</c>, …). What is missing comes
/// from the folder name (<c>Company_Title</c>, the old app's naming) and the folder's date. The text is data:
/// it is kept as the offer's description, never interpreted beyond these labels.
/// </summary>
public static partial class OldOffers
{
    public const string InfoFileName = "info.txt";

    /// <summary>The description limit of the API.</summary>
    public const int MaxDescriptionLength = 60000;

    private const string ContentMarker = "--- Treść oferty ---";

    /// <summary>The old app's stages (with or without their icons) and the new ones.</summary>
    private static readonly (string Name, StageId Stage)[] Stages =
    [
        ("Złożona", StageId.Applied),
        ("Kontakt HR", StageId.HrContact),
        ("Zadanie rekrutacyjne", StageId.RecruitmentTask),
        ("Rozmowa techniczna", StageId.TechnicalInterview),
        ("Etap końcowy", StageId.FinalStage),
        ("Oferta pracy", StageId.JobOffer),
        ("Odrzucona", StageId.Rejected),
        ("Rezygnacja", StageId.Withdrawn),
    ];

    /// <summary>Reads an offer from its folder name, its <c>info.txt</c> (null when there is none) and the folder's date.</summary>
    public static OldOffer Read(string folderName, string? info, DateTimeOffset folderTime)
    {
        ArgumentNullException.ThrowIfNull(folderName);
        var warnings = new List<string>();
        var text = info ?? string.Empty;
        if (info is null)
        {
            warnings.Add("import.warning.noInfo");
        }

        var labels = Labels(text);
        var (folderCompany, folderTitle) = SplitFolderName(folderName);

        // The old app's own format: "Nazwa" is the folder name.
        var company = Clip(CompanyName(First(labels, "Firma", "Company")) ?? folderCompany, 200);
        var title = Clip(First(labels, "Stanowisko", "Position", "Title") ?? folderTitle ?? First(labels, "Nazwa"), 300);
        if (string.IsNullOrWhiteSpace(company) || string.IsNullOrWhiteSpace(title))
        {
            warnings.Add("import.warning.noTitle");
            company = string.IsNullOrWhiteSpace(company) ? Clip(folderName, 200) : company;
            title = string.IsNullOrWhiteSpace(title) ? Clip(folderName, 300) : title;
        }

        var stage = StageFrom(First(labels, "Status"));
        if (First(labels, "Status") is not null && stage is null)
        {
            warnings.Add("import.warning.unknownStatus");
        }

        var url = UrlPattern().Match(First(labels, "Link") ?? text) is { Success: true } match
            ? match.Value.TrimEnd('.', ',', ';', ')')
            : null;
        if (url is { Length: > 2048 })
        {
            url = null;
        }

        var appliedAt = DateFrom(First(labels, "Dodano")) ?? folderTime;
        var description = Description(text);
        if (description is { Length: > MaxDescriptionLength })
        {
            description = description[..MaxDescriptionLength];
            warnings.Add("import.warning.longText");
        }

        return new OldOffer(
            folderName,
            title!,
            company!,
            Clip(First(labels, "Lokalizacja", "Location"), 200),
            WorkModeFrom(First(labels, "Tryb", "Work mode")),
            url,
            stage ?? StageId.Applied,
            appliedAt,
            description,
            warnings);
    }

    /// <summary>The new stage for an old status (with or without its icon); null when it is not one of them.</summary>
    public static StageId? StageFrom(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        var cleaned = status.Trim();
        foreach (var (name, stage) in Stages)
        {
            if (cleaned.EndsWith(name, StringComparison.OrdinalIgnoreCase) || cleaned.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            {
                return stage;
            }
        }

        return Enum.TryParse<StageId>(cleaned, ignoreCase: true, out var known) && Enum.IsDefined(known) ? known : null;
    }

    /// <summary>
    /// A UUIDv7 that is the same for the same folder of the same user: the time of the offer, the rest from the user and
    /// the folder's name (offer IDs are unique across users). The API refuses a second offer with it, so importing again
    /// adds nothing.
    /// </summary>
    public static Guid ImportId(Guid userId, string folderName, DateTimeOffset appliedAt)
    {
        ArgumentNullException.ThrowIfNull(folderName);
        Span<byte> bytes = stackalloc byte[16];
        SHA256.HashData(Encoding.UTF8.GetBytes($"offers-administrator:{userId:N}:{folderName.Trim().ToUpperInvariant()}"))[..16].CopyTo(bytes);
        var millis = Math.Max(0, appliedAt.ToUnixTimeMilliseconds());
        for (var i = 0; i < 6; i++)
        {
            bytes[i] = (byte)(millis >> (8 * (5 - i)));
        }

        bytes[6] = (byte)(0x70 | (bytes[6] & 0x0F));
        bytes[8] = (byte)(0x80 | (bytes[8] & 0x3F));
        return new Guid(bytes, bigEndian: true);
    }

    private static Dictionary<string, string> Labels(string text)
    {
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var header = text.Split(ContentMarker)[0];
        foreach (var line in header.Split('\n'))
        {
            var match = LabelPattern().Match(line.TrimEnd('\r'));
            if (match.Success)
            {
                labels.TryAdd(match.Groups["label"].Value.Trim(), match.Groups["value"].Value.Trim());
            }
        }

        return labels;
    }

    private static string? First(Dictionary<string, string> labels, params string[] names) =>
        names.Select(name => labels.GetValueOrDefault(name)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) && !IsNotGiven(value));

    private static bool IsNotGiven(string value) =>
        value.Trim().ToLowerInvariant() is "nie podano" or "brak" or "-" or "—" or "n/a";

    /// <summary>"Company_Title" (the old app's folder names); a name without "_" is taken as the title.</summary>
    private static (string? Company, string? Title) SplitFolderName(string folderName)
    {
        var parts = folderName.Split('_', 2);
        return parts.Length == 2 && parts[0].Trim().Length > 0 && parts[1].Trim().Length > 0
            ? (parts[0].Trim(), parts[1].Trim())
            : (null, null);
    }

    /// <summary>
    /// The company's name without the notes written after it ("ABAX (Norwegian IoT platform…)" → "ABAX"); the notes stay
    /// in the description.
    /// </summary>
    private static string? CompanyName(string? company)
    {
        if (company is null)
        {
            return null;
        }

        var end = company.IndexOfAny(['(', ';']);
        var name = (end > 0 ? company[..end] : company).Trim().TrimEnd(',', '-', '–').Trim();
        return name.Length > 0 ? name : company;
    }

    private static WorkMode WorkModeFrom(string? mode)
    {
        var value = mode?.ToLowerInvariant() ?? string.Empty;
        if (value.Contains("hybr", StringComparison.Ordinal))
        {
            return WorkMode.Hybrid;
        }

        if (value.Contains("zdal", StringComparison.Ordinal) || value.Contains("remote", StringComparison.Ordinal))
        {
            return WorkMode.Remote;
        }

        return value.Contains("stacjo", StringComparison.Ordinal) || value.Contains("biur", StringComparison.Ordinal) || value.Contains("on-site", StringComparison.Ordinal)
            ? WorkMode.OnSite
            : WorkMode.Unknown;
    }

    private static DateTimeOffset? DateFrom(string? value) =>
        DateTime.TryParseExact(value?.Trim(), ["yyyy-MM-dd HH:mm", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? new DateTimeOffset(date)
            : null;

    /// <summary>The offer's text: after the old app's marker, or the whole file (the hand-written ones are all description).</summary>
    private static string? Description(string text)
    {
        var parts = text.Split(ContentMarker, 2);
        var description = (parts.Length == 2 ? parts[1] : text).Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        return description.Length == 0 ? null : description;
    }

    private static string? Clip(string? value, int length)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length <= length ? trimmed : trimmed[..length].TrimEnd();
    }

    [GeneratedRegex(@"^(?<label>[\p{L} ]{2,30}):\s*(?<value>.*)$")]
    private static partial Regex LabelPattern();

    [GeneratedRegex(@"https?://[^\s<>""']+")]
    private static partial Regex UrlPattern();
}
