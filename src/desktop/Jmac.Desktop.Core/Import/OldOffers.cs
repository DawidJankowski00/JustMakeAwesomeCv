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
/// hand-written one (<c>Firma:</c>, <c>Stanowisko:</c>, <c>Lokalizacja:</c>, <c>Tryb:</c>, …). The fields come from the
/// header (the lines before the first empty line); what is missing comes from the folder name (<c>Company_Title</c>, the
/// old app's naming) and the folder's date. The text is data: it is kept as the offer's description, never interpreted
/// beyond these labels.
/// </summary>
public static partial class OldOffers
{
    public const string InfoFileName = "info.txt";

    /// <summary>The description limit of the API.</summary>
    public const int MaxDescriptionLength = 60000;

    private const string ContentMarker = "--- Treść oferty ---";

    /// <summary>The old app's stages.</summary>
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
        var text = (info ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal);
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
            Link(text),
            stage ?? StageId.Applied,
            appliedAt,
            description,
            warnings);
    }

    /// <summary>
    /// The new stage for an old status (its icon in front is ignored; the rest must be the status itself, so "Nie
    /// złożona" is not "Złożona"); null when it is not one of them.
    /// </summary>
    public static StageId? StageFrom(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        var start = 0;
        while (start < status.Length && !char.IsLetterOrDigit(status[start]))
        {
            start++;
        }

        var cleaned = status[start..].Trim();
        foreach (var (name, stage) in Stages)
        {
            if (cleaned.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return stage;
            }
        }

        return !int.TryParse(cleaned, CultureInfo.InvariantCulture, out _) && Enum.TryParse<StageId>(cleaned, ignoreCase: true, out var known) && Enum.IsDefined(known)
            ? known
            : null;
    }

    /// <summary>
    /// A UUIDv7 that is the same for the same folder of the same user, made only from the user and the folder's name (offer
    /// IDs are unique across users): never from a date, so copying the folders, another time zone or a clock change never
    /// changes it. The API refuses a second offer with it, so importing again adds nothing. Its time part (the API checks
    /// only the version) is a point in 2020–2029 taken from the same hash.
    /// </summary>
    public static Guid ImportId(Guid userId, string folderName)
    {
        ArgumentNullException.ThrowIfNull(folderName);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"offers-administrator:{userId:N}:{folderName.Trim().ToUpperInvariant()}"));
        var tenYears = (ulong)TimeSpan.FromDays(3652).TotalMilliseconds;
        var millis = (ulong)new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() + (BitConverter.ToUInt64(hash, 16) % tenYears);

        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        for (var i = 0; i < 6; i++)
        {
            bytes[i] = (byte)(millis >> (8 * (5 - i)));
        }

        bytes[6] = (byte)(0x70 | (bytes[6] & 0x0F));
        bytes[8] = (byte)(0x80 | (bytes[8] & 0x3F));
        return new Guid(bytes, bigEndian: true);
    }

    /// <summary>
    /// The labels of the header: the lines before the first empty line (and before the old app's marker). Lines like
    /// "Status: …" further down are part of the offer's text, not its fields.
    /// </summary>
    private static Dictionary<string, string> Labels(string text)
    {
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in Header(text))
        {
            var match = LabelPattern().Match(line);
            if (match.Success)
            {
                labels.TryAdd(match.Groups["label"].Value.Trim(), match.Groups["value"].Value.Trim());
            }
        }

        return labels;
    }

    private static IEnumerable<string> Header(string text) =>
        text.Split(ContentMarker)[0].Split('\n')
            .SkipWhile(string.IsNullOrWhiteSpace)
            .TakeWhile(line => !string.IsNullOrWhiteSpace(line));

    /// <summary>
    /// The offer's link: a line labelled "Link…" anywhere (in the hand-written files it is often further down), then the
    /// first address of the header, then the first address of the text (what the old app did). Only an absolute http(s)
    /// address up to the API's 2048 characters.
    /// </summary>
    private static string? Link(string text)
    {
        var labelled = text.Split('\n')
            .Select(line => LinkLabelPattern().Match(line))
            .Where(match => match.Success)
            .Select(match => FirstUrl(match.Groups["value"].Value))
            .FirstOrDefault(url => url is not null);
        return labelled ?? FirstUrl(string.Join('\n', Header(text))) ?? FirstUrl(text);
    }

    private static string? FirstUrl(string text)
    {
        foreach (Match match in UrlPattern().Matches(text))
        {
            var value = match.Value.TrimEnd('.', ',', ';', ')', ']', '>');
            if (value.Length <= 2048 && Uri.TryCreate(value, UriKind.Absolute, out var url)
                && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp) && url.Host.Length > 0)
            {
                return value;
            }
        }

        return null;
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

    /// <summary>"Dodano" is the time on the computer that wrote it (the old app wrote local time).</summary>
    private static DateTimeOffset? DateFrom(string? value) =>
        DateTime.TryParseExact(value?.Trim(), ["yyyy-MM-dd HH:mm", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? new DateTimeOffset(date)
            : null;

    /// <summary>The offer's text: after the old app's marker, or the whole file (the hand-written ones are all description).</summary>
    private static string? Description(string text)
    {
        var parts = text.Split(ContentMarker, 2);
        var description = (parts.Length == 2 ? parts[1] : text).Trim();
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

    [GeneratedRegex(@"^\s*link[^:]{0,40}:\s*(?<value>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex LinkLabelPattern();

    [GeneratedRegex(@"https?://[^\s<>""']+")]
    private static partial Regex UrlPattern();
}
