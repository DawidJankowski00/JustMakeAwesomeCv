using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Updates;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A part of the app in the settings: its version and, when there is something to do or wait for, what.</summary>
public sealed record PartVersionRow(string Name, string Version, string? Note)
{
    /// <summary>Read as one sentence by a screen reader.</summary>
    public string Description => Note is null ? $"{Name}: {Version}" : $"{Name}: {Version}. {Note}";
}

/// <summary>The versions of the desktop app, the local server, the browser extension and the MCP server, in the settings.</summary>
public sealed partial class PartVersionsViewModel(IInstalledParts parts) : ObservableObject
{
    public ObservableCollection<PartVersionRow> Parts { get; } = [];

    /// <summary>The versions could not be read.</summary>
    [ObservableProperty]
    public partial bool HasFailed { get; private set; }

    /// <summary>Reads the versions (again); the rows shown before stay until the new ones are known.</summary>
    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var read = await parts.ReadAsync(cancellationToken);
            Parts.Clear();
            foreach (var part in read)
            {
                Parts.Add(Row(part));
            }

            HasFailed = false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The page was left.
        }
        catch (Exception)
        {
            // Only information: the rest of the settings works without it.
            Parts.Clear();
            HasFailed = true;
        }
    }

    private static PartVersionRow Row(PartVersion part) =>
        new(Texts.Get($"parts.{part.Part}"), VersionText(part), NoteOf(part));

    private static string VersionText(PartVersion part) => part switch
    {
        { State: PartState.NotInstalled } => Texts.Get("parts.notInstalled"),
        { State: PartState.NotRunning } => Texts.Get("parts.notRunning"),
        { Version: null } => Texts.Get("parts.unknownVersion"),
        _ => Texts.Format("updates.version", part.Version),
    };

    /// <summary>What happens next or what to click; nothing for a part that is simply up to date.</summary>
    private static string? NoteOf(PartVersion part) => (part.Part, part.State) switch
    {
        (AppPart.App, PartState.Waiting) => Texts.Format("parts.note.appWaiting", part.Next ?? string.Empty),
        (AppPart.Server, PartState.Behind) => Texts.Get("parts.note.serverBehind"),
        (AppPart.Server, PartState.NotRunning) => Texts.Get("parts.note.serverNotRunning"),
        (AppPart.Extension, PartState.Current) => Texts.Get("parts.note.extensionCurrent"),
        (AppPart.Extension, PartState.Behind) => Texts.Format("parts.note.extensionBehind", part.Next ?? string.Empty),
        (AppPart.Extension, PartState.NotConnected) => Texts.Get("parts.note.extensionNotConnected"),
        (AppPart.Mcp, PartState.Waiting) => Texts.Get("parts.note.mcpWaiting"),
        (AppPart.Mcp, PartState.Behind) => Texts.Format("parts.note.mcpBehind", part.Next ?? string.Empty),
        (_, PartState.NotInstalled) => Texts.Get("parts.note.notInstalled"),
        _ => null,
    };
}
