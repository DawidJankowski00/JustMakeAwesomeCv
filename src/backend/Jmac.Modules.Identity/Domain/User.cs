using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Identity.Domain;

/// <summary>
/// An application user, provisioned just in time on the first authenticated request. Passwords and
/// sign-in methods live in Microsoft Entra External ID; only the subject identifier is stored here.
/// </summary>
public sealed class User : Entity
{
    public const int DefaultAiDailyRequestQuota = 60;

    private User()
    {
    }

    public User(Guid id, string externalSubjectId, string? email, string? displayName, DateTimeOffset now)
        : base(id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalSubjectId);
        ExternalSubjectId = externalSubjectId;
        Email = email;
        DisplayName = displayName;
        LastSeenAt = now;
    }

    public string ExternalSubjectId { get; private set; } = string.Empty;

    public string? Email { get; private set; }

    public string? DisplayName { get; private set; }

    public string PreferredLanguage { get; private set; } = "pl";

    public int AiDailyRequestQuota { get; private set; } = DefaultAiDailyRequestQuota;

    public DateTimeOffset LastSeenAt { get; private set; }

    public void ChangePreferredLanguage(string language) => PreferredLanguage = Languages.Normalize(language);
}

/// <summary>Languages supported by the UI and CV content.</summary>
public static class Languages
{
    public static readonly IReadOnlyList<string> Supported = ["pl", "en"];

    public static bool IsSupported(string? language) =>
        language is not null && Supported.Contains(language.ToLowerInvariant());

    public static string Normalize(string language) =>
        IsSupported(language) ? language.ToLowerInvariant() : throw new ArgumentOutOfRangeException(nameof(language), language, "Unsupported language.");
}
