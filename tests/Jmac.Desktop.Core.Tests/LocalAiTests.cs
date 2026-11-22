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

        Assert.Equal("Claude Code is not signed in: run \"claude\" once and sign in.", _model.FillMessage);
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
    public async Task Saves_the_ai_choice_and_tests_claude_code_in_the_settings()
    {
        var ai = new AiSettings(_settings);
        _local.Status = new LocalAiStatus(LocalAiState.Ready, "2.1.330", "C:/tools/claude.exe");
        var model = new SettingsViewModel(new SettingsService(_settings, new Uri("https://api.example.com/"), Path.GetTempPath()), new FakeThemes(), ai, _local);
        await model.LoadCommand.ExecuteAsync(null);
        Assert.Equal(AiProvider.Server, model.AiProvider?.Value);

        model.AiProvider = model.AiProviders.Single(p => p.Value == AiProvider.ClaudeCode);
        model.ClaudePath = "  C:/tools/claude.exe ";
        await model.SaveCommand.ExecuteAsync(null);
        await model.TestLocalAiCommand.ExecuteAsync(null);

        Assert.Equal(AiProvider.ClaudeCode, await ai.GetProviderAsync(Ct));
        Assert.Equal("C:/tools/claude.exe", await ai.GetClaudePathAsync(Ct));
        Assert.Equal("Claude Code 2.1.330 is ready (C:/tools/claude.exe).", model.AiStatus);
    }

    private class FakeReader(AiProvider provider) : IOfferReader
    {
        public List<string> Texts { get; } = [];

        public Exception? Failure { get; set; }

        public Task<ExtractedOffer> ExtractAsync(string text, string? url, CancellationToken cancellationToken)
        {
            Texts.Add(text);
            return Failure is { } failure
                ? Task.FromException<ExtractedOffer>(failure)
                : Task.FromResult(new ExtractedOffer(".NET Developer", "Acme", "Gdańsk", WorkMode.Hybrid, provider, "model"));
        }
    }

    private sealed class FakeLocal() : FakeReader(AiProvider.ClaudeCode), ILocalAi
    {
        public LocalAiStatus Status { get; set; } = new(LocalAiState.NotInstalled, null, null);

        public Task<LocalAiStatus> CheckAsync(CancellationToken cancellationToken) => Task.FromResult(Status);
    }
}
