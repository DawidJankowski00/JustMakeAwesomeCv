using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class PartVersionsViewModelTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly FakeParts _parts = new();

    public void Dispose() => _culture.Dispose();

    private async Task<PartVersionsViewModel> LoadedAsync(params PartVersion[] parts)
    {
        _parts.Parts = parts;
        var model = new PartVersionsViewModel(_parts);
        await model.LoadCommand.ExecuteAsync(null);
        return model;
    }

    [Fact]
    public async Task Lists_every_part_with_its_version()
    {
        var model = await LoadedAsync(
            new(AppPart.App, PartState.Current, "1.2.0"),
            new(AppPart.Server, PartState.Current, "1.2.0"),
            new(AppPart.Extension, PartState.Current, "1.2.0"),
            new(AppPart.Mcp, PartState.Current, "1.2.0"));

        Assert.Equal(
            ["Desktop app", "Local server with the web app", "Browser extension", "MCP server (Claude Code and Claude Desktop)"],
            model.Parts.Select(part => part.Name));
        Assert.All(model.Parts, part => Assert.Equal("Version 1.2.0", part.Version));
        Assert.False(model.HasFailed);

        // Nothing to do; only the extension says how an open browser gets the version in its folder.
        Assert.Equal(["Browser extension"], model.Parts.Where(part => part.Note is not null).Select(part => part.Name));
        Assert.Equal("Desktop app: Version 1.2.0", model.Parts[0].Description);
    }

    [Theory]
    [InlineData(AppPart.App, PartState.Waiting, "Version 1.3.0 is downloaded: click Restart now")]
    [InlineData(AppPart.Server, PartState.Behind, "A server of another version is still running. Close the app completely")]
    [InlineData(AppPart.Extension, PartState.Behind, "Version 1.3.0 could not be put in the extension folder yet")]
    [InlineData(AppPart.Extension, PartState.NotConnected, "No browser is connected yet")]
    [InlineData(AppPart.Mcp, PartState.Waiting, "Claude still runs the earlier server")]
    [InlineData(AppPart.Mcp, PartState.Behind, "Version 1.3.0 could not replace the server yet")]
    public async Task A_part_that_is_behind_says_what_happens_next_or_what_to_click(AppPart part, PartState state, string note)
    {
        var row = Assert.Single((await LoadedAsync(new PartVersion(part, state, "1.2.0", "1.3.0"))).Parts);

        Assert.Equal("Version 1.2.0", row.Version);
        Assert.StartsWith(note, row.Note, StringComparison.Ordinal);
        Assert.Contains(row.Note!, row.Description, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AppPart.Extension, PartState.NotInstalled, "Not installed", "It comes with the installed app.")]
    [InlineData(AppPart.Mcp, PartState.NotInstalled, "Not installed", "It comes with the installed app.")]
    [InlineData(AppPart.Server, PartState.NotRunning, "Does not answer", "Close the app completely")]
    public async Task A_part_without_a_version_says_why(AppPart part, PartState state, string version, string note)
    {
        var row = Assert.Single((await LoadedAsync(new PartVersion(part, state, null))).Parts);

        Assert.Equal(version, row.Version);
        Assert.StartsWith(note, row.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_version_that_cannot_be_read_is_not_invented()
    {
        var row = Assert.Single((await LoadedAsync(new PartVersion(AppPart.Mcp, PartState.Current, null))).Parts);

        Assert.Equal("Version unknown", row.Version);
    }

    [Fact]
    public async Task Refresh_replaces_the_rows_and_a_failure_is_said()
    {
        var model = await LoadedAsync(new PartVersion(AppPart.Mcp, PartState.Behind, "1.2.0", "1.3.0"));

        _parts.Parts = [new(AppPart.Mcp, PartState.Current, "1.3.0")];
        await model.LoadCommand.ExecuteAsync(null);
        Assert.Equal("Version 1.3.0", Assert.Single(model.Parts).Version);

        _parts.Failure = new InvalidOperationException("broken");
        await model.LoadCommand.ExecuteAsync(null);
        Assert.True(model.HasFailed);
        Assert.Empty(model.Parts);

        _parts.Failure = null;
        await model.LoadCommand.ExecuteAsync(null);
        Assert.False(model.HasFailed);
        Assert.Single(model.Parts);
    }

    [Fact]
    public async Task Speaks_polish()
    {
        using var polish = new UiCulture("pl-PL");

        var row = Assert.Single((await LoadedAsync(new PartVersion(AppPart.App, PartState.Waiting, "1.2.0", "1.3.0"))).Parts);

        Assert.Equal(("Aplikacja na komputer", "Wersja 1.2.0"), (row.Name, row.Version));
        Assert.StartsWith("Wersja 1.3.0 jest pobrana: kliknij Uruchom ponownie teraz", row.Note, StringComparison.Ordinal);
    }

    private sealed class FakeParts : IInstalledParts
    {
        public IReadOnlyList<PartVersion> Parts { get; set; } = [];

        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<PartVersion>> ReadAsync(CancellationToken cancellationToken) =>
            Failure is { } failure ? Task.FromException<IReadOnlyList<PartVersion>>(failure) : Task.FromResult(Parts);
    }
}
