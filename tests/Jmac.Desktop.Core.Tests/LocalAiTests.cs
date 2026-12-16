using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Desktop.Core.Tests;

public sealed class FillFromTextTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemorySettingsStore _settings = new();
    private readonly FakeReader _server = new(AiProvider.Server);
    private readonly FakeLocal _local = new();
    private readonly NewOfferViewModel _model;

    public FillFromTextTests()
    {
        var store = new MemoryOfferStore();
        var client = new FakeOfferClient();
        var network = new FakeNetwork();
        var time = new FakeTimeProvider();
        _model = new NewOfferViewModel(
            client, store, TestSync.Create(store, new MemoryPendingChanges(), client, network, time: time), network, new FakeNavigator(),
            new FakeAuth { Current = new Account("ada@example.com", null, SignInMethod.Development) }, time,
            new OfferAi(new AiSettings(_settings), _server, _local));
        _model.Reset();
    }

    public void Dispose()
    {
        _model.Dispose();
        _culture.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Fills_in_only_the_empty_fields_with_the_server_by_default()
    {
        _model.Company = "Typed by me";
        _model.OfferText = "  Senior .NET Developer at Acme  ";

        await _model.FillCommand.ExecuteAsync(null);

        Assert.Equal(".NET Developer", _model.Title);
        Assert.Equal("Typed by me", _model.Company);
        Assert.Equal("Gdańsk", _model.Location);
        Assert.Equal(WorkMode.Hybrid, _model.WorkMode?.Value);
        Assert.Equal("Senior .NET Developer at Acme", _model.Description);
        Assert.Equal("Filled in by the server's AI. Check the fields before saving.", _model.FillMessage);
        Assert.Equal(["Senior .NET Developer at Acme"], _server.Texts);
        Assert.Empty(_local.Texts);
    }

    [Fact]
    public async Task Uses_claude_code_when_chosen_and_offers_the_server_after_a_local_failure()
    {
        await new AiSettings(_settings).SetProviderAsync(AiProvider.ClaudeCode, Ct);
        _model.OfferText = "Offer";
        _local.Failure = new LocalAiException(LocalAiException.NotSignedIn, "not signed in");

        await _model.FillCommand.ExecuteAsync(null);

        Assert.Equal("Claude Code is not signed in: test it in Settings → AI to see how to sign in.", _model.FillMessage);
        Assert.True(_model.CanTryServer);
        Assert.Empty(_server.Texts);

        await _model.FillOnServerCommand.ExecuteAsync(null);

        Assert.Equal(["Offer"], _server.Texts);
        Assert.False(_model.CanTryServer);
        Assert.Equal(".NET Developer", _model.Title);
    }

    [Fact]
    public async Task Says_when_there_is_no_text_or_the_ai_is_busy()
    {
        await _model.FillCommand.ExecuteAsync(null);
        Assert.Equal("Paste the offer's text first.", _model.FillMessage);

        _model.OfferText = "Offer";
        _server.Failure = new ApiUnavailableException("429");
        await _model.FillCommand.ExecuteAsync(null);
        Assert.Equal("The AI is busy or the daily limit is reached. Try later.", _model.FillMessage);
        Assert.False(_model.CanTryServer);
        Assert.False(_model.IsFilling);
    }

    [Fact]
    public async Task A_reset_form_is_not_filled_by_a_reading_still_running_and_cannot_be_saved_meanwhile()
    {
        await new AiSettings(_settings).SetProviderAsync(AiProvider.ClaudeCode, Ct);
        _model.OfferText = "Offer A";
        _local.Failure = new LocalAiException(LocalAiException.Failed, "failed");
        await _model.FillCommand.ExecuteAsync(null);
        Assert.True(_model.CanTryServer);

        // A slow reading (one that does not stop when asked) is left behind by the reset.
        _local.Failure = null;
        _local.Gate = new TaskCompletionSource();
        var reading = _model.FillCommand.ExecuteAsync(null);
        Assert.True(_model.IsFilling);
        Assert.False(_model.SaveCommand.CanExecute(null));

        _model.Reset();
        _local.Gate.SetResult();
        await reading;

        Assert.Equal((string.Empty, string.Empty, string.Empty, null, false, false),
            (_model.Title, _model.Company, _model.OfferText, _model.FillMessage, _model.CanTryServer, _model.IsFilling));
        Assert.Equal(WorkMode.Unknown, _model.WorkMode?.Value);
        Assert.True(_model.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Testing_claude_code_checks_the_typed_program_without_saving_it()
    {
        var ai = new AiSettings(_settings);
        await ai.SetClaudePathAsync("C:/tools/claude.exe", Ct);
        var model = new SettingsViewModel(new SettingsService(_settings, new Uri("https://api.example.com/"), Path.GetTempPath()), new FakeThemes(), ai, _local);
        await model.LoadCommand.ExecuteAsync(null);

        model.ClaudePath = " D:/try/claude.exe ";
        await model.TestLocalAiCommand.ExecuteAsync(null);
        model.ClaudePath = "  ";
        await model.TestLocalAiCommand.ExecuteAsync(null);

        Assert.Equal(["D:/try/claude.exe", null], _local.Checked);
        Assert.Equal("C:/tools/claude.exe", await ai.GetClaudePathAsync(Ct));
    }

    [Fact]
    public async Task Saves_the_ai_choice_and_tests_claude_code_in_the_settings()
    {
        var ai = new AiSettings(_settings);
        _local.Status = new LocalAiStatus(LocalAiState.Ready, "2.1.330", "C:/tools/claude.exe");
        var model = new SettingsViewModel(new SettingsService(_settings, new Uri("https://api.example.com/"), Path.GetTempPath()), new FakeThemes(), ai, _local);
        await model.LoadCommand.ExecuteAsync(null);
        Assert.Equal(AiProvider.Server, model.AiProvider?.Value);

        model.AiProvider = model.AiProviders.Single(p => p.Value == AiProvider.ClaudeCode);
        await model.SaveTask;
        model.ClaudePath = "  C:/tools/claude.exe ";
        await model.SaveClaudePathCommand.ExecuteAsync(null);
        await model.TestLocalAiCommand.ExecuteAsync(null);

        Assert.Equal(AiProvider.ClaudeCode, await ai.GetProviderAsync(Ct));
        Assert.Equal("C:/tools/claude.exe", await ai.GetClaudePathAsync(Ct));
        Assert.Equal("Claude Code 2.1.330 is ready (C:/tools/claude.exe).", model.AiStatus);
    }

    [Fact]
    public async Task A_program_that_is_not_signed_in_is_named_so_the_user_can_run_it()
    {
        const string Program = @"C:\Users\ada\AppData\Local\Claude-Data\claude_x\claude-code\2.1.334\abc\claude.exe";
        _local.Status = new LocalAiStatus(LocalAiState.NotSignedIn, "2.1.334", Program);
        var model = new SettingsViewModel(new SettingsService(_settings, new Uri("https://api.example.com/"), Path.GetTempPath()), new FakeThemes(), new AiSettings(_settings), _local);
        await model.LoadCommand.ExecuteAsync(null);

        await model.TestLocalAiCommand.ExecuteAsync(null);

        Assert.Equal($"Claude Code 2.1.334 is not signed in: run {Program} once in a terminal and sign in.", model.AiStatus);
    }

    private class FakeReader(AiProvider provider) : IOfferReader
    {
        public List<string> Texts { get; } = [];

        public Exception? Failure { get; set; }

        /// <summary>When set, the answer waits for it (and ignores cancellation, like a slow program).</summary>
        public TaskCompletionSource? Gate { get; set; }

        public async Task<ExtractedOffer> ExtractAsync(string text, string? url, CancellationToken cancellationToken)
        {
            Texts.Add(text);
            if (Gate is { } gate)
            {
                await gate.Task;
            }

            return Failure is { } failure
                ? throw failure
                : new ExtractedOffer(".NET Developer", "Acme", "Gdańsk", WorkMode.Hybrid, provider, "model");
        }
    }

    private sealed class FakeLocal() : FakeReader(AiProvider.ClaudeCode), ILocalAi
    {
        public LocalAiStatus Status { get; set; } = new(LocalAiState.NotInstalled, null, null);

        public List<string?> Checked { get; } = [];

        public Task<LocalAiStatus> CheckAsync(string? program, CancellationToken cancellationToken)
        {
            Checked.Add(program);
            return Task.FromResult(Status);
        }
    }
}
