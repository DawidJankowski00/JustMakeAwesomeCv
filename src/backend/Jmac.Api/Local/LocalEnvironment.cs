namespace Jmac.Api.Local;

/// <summary>Helpers for detecting the <c>Local</c> hosting environment used by the local edition.</summary>
public static class LocalEnvironment
{
    public const string EnvironmentName = "Local";

    public static bool IsLocal(this IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return environment.IsEnvironment(EnvironmentName);
    }
}
