using System.ComponentModel.DataAnnotations;

namespace Jmac.Api;

/// <summary>JWT bearer settings for Microsoft Entra External ID (section <c>Auth</c>).</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Token issuer authority, e.g. <c>https://{tenant}.ciamlogin.com/{tenantId}/v2.0</c>.</summary>
    public string? Authority { get; init; }

    /// <summary>Application ID URI or client ID of the API registration.</summary>
    [Required]
    public string Audience { get; init; } = string.Empty;
}
