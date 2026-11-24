using Jmac.Desktop.Core.Local;
using Microsoft.Win32;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>
/// Manages "Start with Windows" via <c>HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run</c>,
/// launching the app with <c>--minimized</c> so it starts in the system tray.
/// </summary>
public sealed class WindowsAutoStart : IWindowsAutoStart
{
    public const string DefaultRunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "JustMakeAwsomeCv";
    public const string MinimizedArgument = "--minimized";

    private readonly string _keyPath;
    private readonly string _valueName;
    private readonly Func<string?> _executablePathProvider;

    public WindowsAutoStart()
        : this(DefaultRunKeyPath, DefaultValueName, static () => Environment.ProcessPath)
    {
    }

    internal WindowsAutoStart(string keyPath, string valueName, Func<string?> executablePathProvider)
    {
        _keyPath = keyPath;
        _valueName = valueName;
        _executablePathProvider = executablePathProvider;
    }

    public bool Supported => OperatingSystem.IsWindows();

    public bool IsEnabled()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var key = Registry.CurrentUser.OpenSubKey(_keyPath, writable: false);
        var value = key?.GetValue(_valueName) as string;
        return !string.IsNullOrWhiteSpace(value);
    }

    public void SetEnabled(bool enabled)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(_keyPath, writable: true);
        if (!enabled)
        {
            key.DeleteValue(_valueName, throwOnMissingValue: false);
            return;
        }

        var exe = _executablePathProvider();
        if (string.IsNullOrWhiteSpace(exe))
        {
            throw new InvalidOperationException("Cannot determine the application executable path.");
        }

        key.SetValue(_valueName, $"\"{exe}\" {MinimizedArgument}", RegistryValueKind.String);
    }
}
