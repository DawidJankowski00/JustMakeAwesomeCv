using Jmac.Desktop.Core.Local;
using Microsoft.Win32;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>Registers the app for its own addresses (<see cref="WebAppLink"/>) for the current user (Windows).</summary>
public sealed class WebAppProtocol
{
    public const string DefaultClassesPath = @"Software\Classes";

    private readonly string _keyPath;
    private readonly Func<string?> _executablePathProvider;

    public WebAppProtocol()
        : this(DefaultClassesPath, static () => Environment.ProcessPath)
    {
    }

    internal WebAppProtocol(string classesPath, Func<string?> executablePathProvider)
    {
        _keyPath = $@"{classesPath}\{WebAppLink.Scheme}";
        _executablePathProvider = executablePathProvider;
    }

    private string? Command => _executablePathProvider() is { Length: > 0 } program ? $"\"{program}\" \"%1\"" : null;

    /// <summary>Points the addresses at this program (at every start: a newer version may be elsewhere).</summary>
    public void Register()
    {
        if (!OperatingSystem.IsWindows() || Command is not { } command)
        {
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(_keyPath, writable: true);
        key.SetValue(null, "URL:JustMakeAwsomeCv", RegistryValueKind.String);
        key.SetValue("URL Protocol", string.Empty, RegistryValueKind.String);
        using var open = key.CreateSubKey(@"shell\open\command", writable: true);
        open.SetValue(null, command, RegistryValueKind.String);
    }

    /// <summary>Removes the registration when it is this program's (another installation's stays).</summary>
    public void Unregister()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using (var open = Registry.CurrentUser.OpenSubKey($@"{_keyPath}\shell\open\command", writable: false))
        {
            if (Command is not { } command || !string.Equals(open?.GetValue(null) as string, command, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        Registry.CurrentUser.DeleteSubKeyTree(_keyPath, throwOnMissingSubKey: false);
    }
}
