using System.ComponentModel.DataAnnotations;

namespace Jmac.Api;

/// <summary>JWT bearer settings (section <c>Auth</c>).</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Optional external OpenID Connect authority (unused in the local edition).</summary>
    public string? Authority { get; init; }

    /// <summary>Expected token audience.</summary>
    [Required]
    public string Audience { get; init; } = string.Empty;
}
