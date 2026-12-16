using CommunityToolkit.Mvvm.ComponentModel;
using Jmac.Desktop.Core.Resources;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>The sections of the settings, the everyday one first.</summary>
public enum SettingsSection
{
    General,
    Ai,
    WebApp,
    Claude,
    Data,
    Updates,
}

/// <summary>
/// A section in the list of sections: its name and one line that says whether it is set up. The same object for as long as
/// the page lives, so the keyboard focus stays on the chosen one.
/// </summary>
public sealed partial class SettingsSectionItem(SettingsSection section) : ObservableObject
{
    public SettingsSection Section => section;

    public string Title { get; } = Texts.Get($"settings.section.{section}");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string State { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsSelected { get; set; }

    public string AccessibleName => IsSelected ? Texts.Format("settings.sectionSelected", Title, State) : $"{Title}, {State}";
}

/// <summary>What happened to the last change of one setting, shown next to it.</summary>
public sealed partial class SettingNote : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasText))]
    public partial string? Text { get; private set; }

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    public bool HasText => Text is not null;

    internal void Say(string? text)
    {
        IsError = false;
        Text = text;
    }

    internal void Fail(string text)
    {
        IsError = true;
        Text = text;
    }
}

/// <summary>Opens the settings on one section, from another page (the settings page may be open already, or not made yet).</summary>
public sealed class SettingsLink
{
    private SettingsSection? _asked;

    internal event EventHandler? Asked;

    public void Ask(SettingsSection section)
    {
        _asked = section;
        Asked?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The section asked for, once.</summary>
    internal SettingsSection? Take()
    {
        var asked = _asked;
        _asked = null;
        return asked;
    }
}
