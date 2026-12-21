using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Jmac.Mcp.Tools;

/// <summary>
/// Read tools over what is kept in the user's account, not on this computer: the profile library and the CVs. They use the
/// desktop app's sign-in (the server never signs in by itself), so they work only while the user is signed in there.
/// </summary>
[McpServerToolType]
public sealed class AccountTools(LocalData data)
{
    /// <summary>The sections get_profile can return.</summary>
    public static readonly IReadOnlyList<string> Sections = ["skills", "experiences", "projects", "certifications", "educations", "languages"];

    /// <summary>Said by every tool that gives one section of the profile.</summary>
    private const string SectionNote =
        "The whole section of My skills, with the ids; empty when the user has none. Use only these facts about the user. " +
        "For several sections at once use get_profile. Read from the user's account: needs the user signed in to the desktop app.";

    /// <summary>What a CV's personal section keeps: the name and the headline, never contact data or the photo.</summary>
    private static readonly HashSet<string> SharedPersonalFields = new(StringComparer.Ordinal) { "fullName", "title" };

    [McpServerTool(Name = "get_profile", Title = "Get the user's profile", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("The user's profile library: skills, positions with their bullets, projects with their elements, certificates, education and languages, in Polish and English. These are the only facts to use about the user (never add skills or experience). For a single section there are get_skills, get_experiences, get_projects, get_certifications, get_educations and get_languages. Read from the user's account: needs the user signed in to the desktop app.")]
    public async Task<ProfileResult> GetProfileAsync(
        [Description("Only these sections (skills, experiences, projects, certifications, educations, languages); all when empty.")] string[]? sections = null,
        CancellationToken cancellationToken = default)
    {
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in sections ?? [])
        {
            if (!Sections.Contains(section.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                throw new McpException($"sections may contain: {string.Join(", ", Sections)}.");
            }

            wanted.Add(section.Trim());
        }

        bool Has(string section) => wanted.Count == 0 || wanted.Contains(section);
        var profile = await SharedProfileAsync(cancellationToken);
        return new ProfileResult(
            Has("skills") ? profile.Skills : null,
            Has("experiences") ? profile.Experiences : null,
            Has("projects") ? profile.Projects : null,
            Has("certifications") ? profile.Certifications : null,
            Has("educations") ? profile.Educations : null,
            Has("languages") ? profile.Languages : null);
    }

    [McpServerTool(Name = "get_skills", Title = "Get the user's skills", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("All skills of the user with their category, level (1-5), years of experience, last year of use and note. " + SectionNote)]
    public async Task<SkillList> GetSkillsAsync(CancellationToken cancellationToken = default) =>
        new((await SharedProfileAsync(cancellationToken)).Skills);

    [McpServerTool(Name = "get_experiences", Title = "Get the user's positions", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("All positions of the user with their dates, technologies and bullets in Polish and English. " + SectionNote)]
    public async Task<ExperienceList> GetExperiencesAsync(CancellationToken cancellationToken = default) =>
        new((await SharedProfileAsync(cancellationToken)).Experiences);

    [McpServerTool(Name = "get_projects", Title = "Get the user's projects", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("All projects of the user with their descriptions and elements in Polish and English; the address of a project that is not public is left out. " + SectionNote)]
    public async Task<ProjectList> GetProjectsAsync(CancellationToken cancellationToken = default) =>
        new((await SharedProfileAsync(cancellationToken)).Projects);

    [McpServerTool(Name = "get_certifications", Title = "Get the user's certificates", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("All certificates of the user with the issuer and the date. " + SectionNote)]
    public async Task<CertificationList> GetCertificationsAsync(CancellationToken cancellationToken = default) =>
        new((await SharedProfileAsync(cancellationToken)).Certifications);

    [McpServerTool(Name = "get_educations", Title = "Get the user's education", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("All schools and degrees of the user. " + SectionNote)]
    public async Task<EducationList> GetEducationsAsync(CancellationToken cancellationToken = default) =>
        new((await SharedProfileAsync(cancellationToken)).Educations);

    [McpServerTool(Name = "get_languages", Title = "Get the languages the user speaks", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("All languages the user speaks with their levels. " + SectionNote)]
    public async Task<LanguageList> GetLanguagesAsync(CancellationToken cancellationToken = default) =>
        new((await SharedProfileAsync(cancellationToken)).Languages);

    /// <summary>
    /// The profile as Claude may read it, the only way the tools get it: a project that is not public keeps its address to
    /// itself (as in the CVs made from the profile).
    /// </summary>
    private async Task<ProfileLibrary> SharedProfileAsync(CancellationToken cancellationToken)
    {
        var profile = await FromAccountAsync(data, () => data.Profile.GetProfileAsync(cancellationToken), cancellationToken);
        return profile with { Projects = [.. profile.Projects.Select(project => project.IsPublic ? project : project with { Link = null })] };
    }

    [McpServerTool(Name = "list_cvs", Title = "List the user's CVs", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("The user's CVs (their main CV per language, the generated ones and the ones tailored to offers), newest first. Read from the user's account: needs the user signed in to the desktop app.")]
    public async Task<CvList> ListCvsAsync(CancellationToken cancellationToken = default)
    {
        var cvs = await FromAccountAsync(data, () => data.Cvs.GetCvsAsync(cancellationToken), cancellationToken);
        return new CvList([.. cvs.OrderByDescending(cv => cv.UpdatedAt).Select(cv => new CvItem(cv.Id, cv.Name, cv.Language, cv.IsMain, cv.CurrentVersionNo, cv.SourceOfferId, cv.UpdatedAt))]);
    }

    [McpServerTool(Name = "get_cv", Title = "Get a CV", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("A CV's current content in the CVMaker format, without contact data and the photo. Read from the user's account: needs the user signed in to the desktop app.")]
    public async Task<CvContent> GetCvAsync([Description("The CV's id from list_cvs.")] Guid cvId, CancellationToken cancellationToken = default)
    {
        var cv = await FromAccountAsync(data, () => data.Cvs.GetCvAsync(cvId, cancellationToken), cancellationToken);
        return Shared(cv);
    }

    [McpServerTool(Name = "get_main_cv", Title = "Get the user's main CV in a language", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("The user's main CV in Polish or English: its current content in the CVMaker format, without contact data and the photo. Use it instead of list_cvs and get_cv when the user means their main CV. Read from the user's account: needs the user signed in to the desktop app.")]
    public async Task<CvContent> GetMainCvAsync([Description("pl or en.")] string language, CancellationToken cancellationToken = default)
    {
        var wanted = language?.Trim().ToLowerInvariant();
        if (wanted is not ("pl" or "en"))
        {
            throw new McpException("language must be pl or en.");
        }

        var cvs = await FromAccountAsync(data, () => data.Cvs.GetCvsAsync(cancellationToken), cancellationToken);
        var main = cvs.Where(cv => cv.IsMain).ToList();
        if (main.Find(cv => cv.Language == wanted) is not { } chosen)
        {
            var others = main.Count == 0
                ? "No language has one."
                : $"There is one in: {string.Join(", ", main.Select(cv => cv.Language).Order(StringComparer.Ordinal))}.";
            throw new McpException(
                $"The user has no main CV in {(wanted == "pl" ? "Polish (pl)" : "English (en)")}. {others} " +
                "The user chooses the main CV in the app (My CVs, Make main); list_cvs shows every CV.");
        }

        return Shared(await FromAccountAsync(data, () => data.Cvs.GetCvAsync(chosen.Id, cancellationToken), cancellationToken));
    }

    /// <summary>A CV as Claude may read it.</summary>
    private static CvContent Shared(CvDocument cv) =>
        new(new CvItem(cv.Id, cv.Name, cv.Language, cv.IsMain, cv.VersionNo, cv.SourceOfferId, cv.UpdatedAt), WithoutContactData(cv.Content));

    /// <summary>
    /// The CV's content with its personal section cut to the name and the headline, and without the health data of its
    /// extra section (a disability and its degree).
    /// </summary>
    internal static JsonElement WithoutContactData(JsonElement content)
    {
        if (JsonNode.Parse(content.GetRawText()) is not JsonObject document)
        {
            return content;
        }

        // Every spelling of "personal" goes (the CV keeps fields it does not know); only the section itself comes back cut.
        var personal = document["personal"] as JsonObject;
        var spellings = document.Select(field => field.Key).Where(key => key.Equals("personal", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var key in spellings)
        {
            document.Remove(key);
        }

        if (spellings.Count > 0)
        {
            var shared = new JsonObject();
            foreach (var (name, value) in personal ?? [])
            {
                if (SharedPersonalFields.Contains(name))
                {
                    shared[name] = value?.DeepClone();
                }
            }

            document["personal"] = shared;
        }

        foreach (var extra in document.Where(field => field.Key.Equals("extra", StringComparison.OrdinalIgnoreCase)).Select(field => field.Value).OfType<JsonObject>())
        {
            foreach (var key in extra.Select(field => field.Key).Where(key => HealthFields.Contains(key)).ToList())
            {
                extra.Remove(key);
            }
        }

        return JsonSerializer.SerializeToElement(document);
    }

    /// <summary>
    /// Whether a place of a CV holds contact data, the photo or health data: Claude may learn that it changed, never what it holds.
    /// The same rule as <see cref="WithoutContactData"/>.
    /// </summary>
    internal static bool IsHidden(string place)
    {
        var parts = place.Split('.', 2);
        return parts[0].Equals("personal", StringComparison.OrdinalIgnoreCase)
            ? parts[0] != "personal" || parts.Length < 2 || !SharedPersonalFields.Contains(parts[1])
            : parts[0].Equals("extra", StringComparison.OrdinalIgnoreCase) && parts.Length == 2 && HealthFields.Contains(parts[1].Split('.')[0]);
    }

    /// <summary>Health data a CV may hold (special-category data under the GDPR): never shared.</summary>
    private static readonly HashSet<string> HealthFields = new(StringComparer.OrdinalIgnoreCase) { "disability", "disabilityDegree" };

    /// <summary>Runs a read of the account with the desktop app's sign-in, and says what to do when it cannot.</summary>
    internal static async Task<T> FromAccountAsync<T>(LocalData data, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(read);
        var auth = data.Auth;
        if (!auth.Methods.Local && !auth.Methods.Microsoft)
        {
            throw new McpException(
                "The profile and the CVs are kept in the user's account, and this computer's desktop app has no local or Microsoft sign-in " +
                "the server could use. The offers and their files are available.");
        }

        if (!await auth.RestoreAsync(cancellationToken))
        {
            throw new McpException("Nobody is signed in to the JustMakeAwsomeCv desktop app: ask the user to sign in there, then try again.");
        }

        try
        {
            return await read();
        }
        catch (SessionExpiredException)
        {
            throw new McpException("The desktop app's session has ended: ask the user to sign in there again, then try again.");
        }
        catch (ApiUnavailableException)
        {
            throw new McpException(
                "The user's account could not be reached (is this computer offline?). The profile and the CVs are read from the account; " +
                "the offers and their files on this computer are still available.");
        }
        catch (ApiRejectedException rejected) when (rejected.Code == CvNotFound)
        {
            throw new McpException("No CV has this id: use list_cvs.");
        }
        catch (ApiRejectedException rejected) when (rejected.Code == "offer_not_found")
        {
            throw new McpException(
                "The offer is not in the user's account yet: it is saved on this computer and waits for the next sync (every few " +
                "minutes while the user is signed in to the desktop app). Try again later. Nothing was saved.");
        }
        catch (ApiRejectedException rejected) when (rejected.Code == "profile_empty")
        {
            throw new McpException("The user's profile is empty: ask the user to add positions, projects or skills in the app first. Nothing was saved.");
        }
        catch (ApiRejectedException rejected) when (rejected.Code == "cv_base_missing")
        {
            throw new McpException(
                "There is no main CV in this language to take the personal data and the template from: name another CV as baseCvId " +
                "(list_cvs), or ask the user to choose a main CV in the app (My CVs, Make main). Nothing was saved.");
        }
        catch (ApiRejectedException rejected) when (rejected.Code == "generated_cvs_limit")
        {
            throw new McpException("The most CVs allowed within an hour were generated: try again later. Nothing was saved.");
        }
        catch (ApiRejectedException rejected)
        {
            throw new McpException($"The user's account refused the request ({rejected.Code ?? "no reason given"}).");
        }
    }

    /// <summary>The API's problem code for a CV the user does not have.</summary>
    private const string CvNotFound = "cv_not_found";
}
