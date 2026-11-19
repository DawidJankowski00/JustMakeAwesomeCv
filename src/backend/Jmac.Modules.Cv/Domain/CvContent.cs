using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jmac.SharedKernel.Results;

namespace Jmac.Modules.Cv.Domain;

/// <summary>
/// Validated CV content in the CVMaker JSON schema. The schema stays backward compatible: unknown
/// properties are preserved, and <c>schemaVersion</c> is added (version 1 = CVMaker as of 2026).
/// </summary>
public sealed class CvContent
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxBytes = 2 * 1024 * 1024;

    private static readonly string[] Sections =
        ["settings", "personal", "summary", "experience", "education", "projects", "certifications", "languages", "skills"];

    private CvContent(string json, int schemaVersion, string language, string templateId)
    {
        Json = json;
        SchemaVersion = schemaVersion;
        Language = language;
        TemplateId = templateId;
    }

    public string Json { get; }

    public int SchemaVersion { get; }

    public string Language { get; }

    public string TemplateId { get; }

    public static Result<CvContent> Parse(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return Error.Validation("cv_content_invalid", "CV content must be a JSON object in the CVMaker format.");
        }

        if (JsonNode.Parse(element.GetRawText()) is not JsonObject root || !Sections.Any(root.ContainsKey))
        {
            return Error.Validation("cv_content_invalid", "CV content does not contain any CVMaker section.");
        }

        var schemaVersion = root["schemaVersion"] is JsonValue value && value.TryGetValue(out int parsed) ? parsed : CurrentSchemaVersion;
        if (schemaVersion is < 1 or > CurrentSchemaVersion)
        {
            return Error.Validation("cv_schema_unsupported", $"Schema version {schemaVersion} is not supported.");
        }

        root["schemaVersion"] = schemaVersion;
        var settings = root["settings"] as JsonObject;
        var language = settings?["lang"] is JsonValue lang && lang.TryGetValue(out string? langValue)
            && string.Equals(langValue?.Trim(), "en", StringComparison.OrdinalIgnoreCase)
            ? "en"
            : "pl";
        var templateId = settings?["template"] is JsonValue template && template.TryGetValue(out string? id) && !string.IsNullOrWhiteSpace(id)
            ? id.Trim()
            : "awesome";

        var json = root.ToJsonString();
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            return Error.Validation("cv_content_too_large", "CV content is larger than 2 MB. Upload the photo separately.");
        }

        return new CvContent(json, schemaVersion, language, templateId[..Math.Min(templateId.Length, 50)]);
    }

    /// <summary>Rebuilds content from a stored version (used when restoring).</summary>
    public static CvContent FromStored(string json, int schemaVersion, string language, string templateId) =>
        new(json, schemaVersion, language, templateId);
}
