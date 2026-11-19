using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Identity.Domain;

/// <summary>Preferences shared by the web app, the desktop app and the extension. One row per user.</summary>
public sealed class UserSettings : UserOwnedEntity
{
    public static readonly IReadOnlyList<string> DefaultFolderTemplate =
        ["CV", "Recruitment tasks", "Correspondence", "Notes", "Other"];

    private List<string> _folderTemplate = [.. DefaultFolderTemplate];

    private UserSettings()
    {
    }

    /// <summary>Creates default settings; the row ID equals the user ID.</summary>
    public UserSettings(Guid userId)
        : base(userId, userId)
    {
    }

    public string DefaultCvLanguage { get; private set; } = "pl";

    public string DefaultTemplate { get; private set; } = "awesome";

    public Theme Theme { get; private set; } = Theme.System;

    public IReadOnlyList<string> FolderTemplate => _folderTemplate;

    public void Update(string defaultCvLanguage, string defaultTemplate, Theme theme, IEnumerable<string> folderTemplate)
    {
        ArgumentNullException.ThrowIfNull(folderTemplate);
        DefaultCvLanguage = Languages.Normalize(defaultCvLanguage);
        DefaultTemplate = defaultTemplate;
        Theme = theme;
        _folderTemplate = folderTemplate.Select(name => name.Trim()).Where(name => name.Length > 0).ToList();
    }
}

public enum Theme
{
    System = 0,
    Light = 1,
    Dark = 2,
}
