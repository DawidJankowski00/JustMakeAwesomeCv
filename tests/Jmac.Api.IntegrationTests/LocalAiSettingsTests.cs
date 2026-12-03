using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Local;
using Jmac.Modules.Ai.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using WireMock.ResponseBuilders;

namespace Jmac.Api.IntegrationTests;

/// <summary>
/// Verifies the local Gemini API key store and endpoints: Data Protection storage, hot key reload without restart,
/// absence from logs and responses, restart persistence, unreadable-file recovery, and local daily quota setting.
/// </summary>
public sealed class LocalAiSettingsTests(ApiFactory factory) : IDisposable
{
    private const string SettingsUri = "/api/v1/local/settings/ai";
    private const string TestKeyUri = "/api/v1/local/settings/ai/test";
    private const string TokenUri = "/api/v1/local/token";
    private const string ExtractUri = "/api/v1/ai/extract-offer";
    private const string UsageUri = "/api/v1/ai/usage";
    private const string ModelsUri = "/api/v1/local/settings/ai/models";

    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("jmac-local-ai-").FullName;
    private readonly List<LocalAiHost> _hosts = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object SampleOfferOutput() => new
    {
        title = ".NET Developer",
        company = "Acme",
        location = "Warszawa",
        workMode = "Hybrid",
        seniority = "Senior",
        contractTypes = new[] { "B2B" },
        salary = new { min = 18000, max = 24000, currency = "PLN", period = "Month", isGross = false },
        requiredSkills = new[] { "C#" },
        niceToHaveSkills = Array.Empty<string>(),
        responsibilities = new[] { "Build APIs" },
        language = "EN",
    };

    public void Dispose()
    {
        foreach (var host in _hosts)
        {
            host.Dispose();
        }

        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private LocalAiHost StartHost(
        LogCapture? logCapture = null, int? dailyQuotaOverride = null, int? timeoutSeconds = null, string? geminiUrl = null)
    {
        var host = new LocalAiHost(factory, _dataDirectory, logCapture, dailyQuotaOverride, timeoutSeconds, geminiUrl);
        _hosts.Add(host);
        return host;
    }

    private async Task<HttpClient> CreateAuthorizedClientAsync(LocalAiHost host)
    {
        var client = host.CreateClient();
        var secret = Convert.ToBase64String(
            LocalClientSecretStore.UnprotectBytes(await File.ReadAllBytesAsync(Path.Combine(_dataDirectory, "server", "local-client.key"), Ct)));
        var tokenResponse = await client.PostJsonAsync(TokenUri, new LocalTokenRequest(secret));
        tokenResponse.EnsureSuccessStatusCode();
        var token = (await tokenResponse.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Endpoints_require_authentication()
    {
        var host = StartHost();
        using var client = host.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(new Uri(SettingsUri, UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest("some-key"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostJsonAsync(TestKeyUri, new TestLocalAiKeyRequest("some-key"))).StatusCode);
    }

    [Fact]
    public async Task Without_key_ai_answers_not_configured_and_uses_high_local_daily_quota()
    {
        var host = StartHost();
        using var client = await CreateAuthorizedClientAsync(host);

        var settingsResponse = await client.GetAsync(new Uri(SettingsUri, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, settingsResponse.StatusCode);
        var settings = await settingsResponse.ReadJsonAsync<LocalAiSettingsResponse>();
        Assert.False(settings.Configured);
        Assert.Equal(1000, settings.DailyRequestQuota);

        var extractResponse = await client.PostJsonAsync(ExtractUri, new ExtractOfferRequest($"Senior .NET {GeminiFake.NewMarker()}"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, extractResponse.StatusCode);
        Assert.Equal("ai_not_configured", (await extractResponse.ReadProblemAsync()).Code);

        var usage = await (await client.GetAsync(new Uri(UsageUri, UriKind.Relative), Ct)).ReadJsonAsync<AiUsageResponse>();
        Assert.Equal(1000, usage.Limit);
        Assert.All(usage.Features, feature =>
        {
            Assert.False(feature.Available);
            Assert.Equal("ai_not_configured", feature.Reason);
        });
    }

    [Fact]
    public async Task Key_never_appears_in_logs_or_responses_and_is_not_stored_in_clear_text()
    {
        const string SecretKey = "AIzaSy-very-secret-key-never-log-or-echo-774411";
        var logCapture = new LogCapture();
        var host = StartHost(logCapture);
        using var client = await CreateAuthorizedClientAsync(host);

        var marker = GeminiFake.NewMarker();
        factory.Gemini.Answer(marker, SampleOfferOutput());
        factory.Gemini.Answer("Reply with OK.", new { ok = true });

        var putResponse = await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(SecretKey));
        var putBody = await putResponse.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, putResponse.StatusCode);
        Assert.DoesNotContain(SecretKey, putBody, StringComparison.Ordinal);

        var getResponse = await client.GetAsync(new Uri(SettingsUri, UriKind.Relative), Ct);
        var getBody = await getResponse.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        Assert.DoesNotContain(SecretKey, getBody, StringComparison.Ordinal);

        var testResponse = await client.PostJsonAsync(TestKeyUri, new TestLocalAiKeyRequest(SecretKey));
        var testBody = await testResponse.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, testResponse.StatusCode);
        Assert.DoesNotContain(SecretKey, testBody, StringComparison.Ordinal);

        var extractResponse = await client.PostJsonAsync(ExtractUri, new ExtractOfferRequest($"Offer {marker}"));
        var extractBody = await extractResponse.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, extractResponse.StatusCode);
        Assert.DoesNotContain(SecretKey, extractBody, StringComparison.Ordinal);

        var deleteResponse = await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(null));
        var deleteBody = await deleteResponse.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, deleteResponse.StatusCode);
        Assert.DoesNotContain(SecretKey, deleteBody, StringComparison.Ordinal);

        // Re-save to inspect the file on disk: must not contain the plaintext key bytes.
        await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(SecretKey));
        var keyFile = Path.Combine(_dataDirectory, "server", "gemini-api.key");
        Assert.True(File.Exists(keyFile));
        var diskText = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(keyFile, Ct));
        Assert.DoesNotContain(SecretKey, diskText, StringComparison.Ordinal);

        // Check every captured log line across the entire run.
        Assert.NotEmpty(logCapture.Lines);
        Assert.DoesNotContain(logCapture.Lines, line => line.Contains(SecretKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Changing_key_updates_wiremock_calls_without_restart_and_survives_restart()
    {
        const string FirstKey = "gemini-key-first-version-111";
        const string SecondKey = "gemini-key-second-version-222";

        var firstHost = StartHost();
        using (var client = await CreateAuthorizedClientAsync(firstHost))
        {
            var put1 = await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(FirstKey));
            Assert.Equal(HttpStatusCode.OK, put1.StatusCode);

            var marker1 = GeminiFake.NewMarker();
            factory.Gemini.Answer(marker1, SampleOfferOutput());
            var extract1 = await client.PostJsonAsync(ExtractUri, new ExtractOfferRequest($"Offer {marker1}"));
            Assert.Equal(HttpStatusCode.OK, extract1.StatusCode);
            Assert.Equal(FirstKey, Assert.Single(factory.Gemini.Calls(marker1)).ApiKey);

            // Change the key on the same running host — next Gemini call must use SecondKey immediately.
            var put2 = await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(SecondKey));
            Assert.Equal(HttpStatusCode.OK, put2.StatusCode);

            var marker2 = GeminiFake.NewMarker();
            factory.Gemini.Answer(marker2, SampleOfferOutput());
            var extract2 = await client.PostJsonAsync(ExtractUri, new ExtractOfferRequest($"Offer {marker2}"));
            Assert.Equal(HttpStatusCode.OK, extract2.StatusCode);
            Assert.Equal(SecondKey, Assert.Single(factory.Gemini.Calls(marker2)).ApiKey);
        }

        // Restart the API against the same data directory: SecondKey must still be loaded and used.
        await firstHost.DisposeAsync();
        var secondHost = StartHost();
        using (var client = await CreateAuthorizedClientAsync(secondHost))
        {
            var status = await (await client.GetAsync(new Uri(SettingsUri, UriKind.Relative), Ct)).ReadJsonAsync<LocalAiSettingsResponse>();
            Assert.True(status.Configured);

            var marker3 = GeminiFake.NewMarker();
            factory.Gemini.Answer(marker3, SampleOfferOutput());
            var extract3 = await client.PostJsonAsync(ExtractUri, new ExtractOfferRequest($"Offer {marker3}"));
            Assert.Equal(HttpStatusCode.OK, extract3.StatusCode);
            Assert.Equal(SecondKey, Assert.Single(factory.Gemini.Calls(marker3)).ApiKey);

            // Removing the key makes AI immediately return ai_not_configured without restart.
            var remove = await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(null));
            Assert.Equal(HttpStatusCode.OK, remove.StatusCode);
            Assert.False((await remove.ReadJsonAsync<LocalAiSettingsResponse>()).Configured);

            var extract4 = await client.PostJsonAsync(ExtractUri, new ExtractOfferRequest($"Offer {GeminiFake.NewMarker()}"));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, extract4.StatusCode);
            Assert.Equal("ai_not_configured", (await extract4.ReadProblemAsync()).Code);
        }
    }

    [Fact]
    public async Task Test_endpoint_reports_not_configured_ok_and_invalid_key()
    {
        var host = StartHost();
        using var client = await CreateAuthorizedClientAsync(host);

        var none = await (await client.PostJsonAsync(TestKeyUri, new TestLocalAiKeyRequest(null))).ReadJsonAsync<TestLocalAiKeyResponse>();
        Assert.False(none.Ok);
        Assert.Equal("not_configured", none.Status);

        factory.Gemini.Answer("Reply with OK.", new { ok = true });
        var ok = await (await client.PostJsonAsync(TestKeyUri, new TestLocalAiKeyRequest("valid-candidate-key"))).ReadJsonAsync<TestLocalAiKeyResponse>();
        Assert.True(ok.Ok);
        Assert.Equal("ok", ok.Status);

        factory.Gemini.Reject("Reply with OK.", 403);
        var bad = await (await client.PostJsonAsync(TestKeyUri, new TestLocalAiKeyRequest("bad-candidate-key"))).ReadJsonAsync<TestLocalAiKeyResponse>();
        Assert.False(bad.Ok);
        Assert.Equal("invalid_key", bad.Status);
    }

    [Theory]
    [InlineData(400, "INVALID_ARGUMENT", "API key not valid. Please pass a valid API key.", "invalid_key")]
    [InlineData(401, "UNAUTHENTICATED", "Request had invalid authentication credentials.", "invalid_key")]
    [InlineData(403, "PERMISSION_DENIED", "Method doesn't allow unregistered callers.", "invalid_key")]
    [InlineData(400, "INVALID_ARGUMENT", "Budget 0 is invalid. This model only works in thinking mode.", "request_rejected")]
    [InlineData(400, "FAILED_PRECONDITION", "User location is not supported for the API use.", "region_unsupported")]
    [InlineData(404, "NOT_FOUND", "models/test-model is not found for API version v1beta.", "model_unavailable")]
    [InlineData(429, "RESOURCE_EXHAUSTED", "You exceeded your current quota.", "rate_limited")]
    [InlineData(500, "INTERNAL", "An internal error has occurred.", "provider_error")]
    [InlineData(503, "UNAVAILABLE", "The model is overloaded. Please try again later.", "provider_error")]
    public async Task Test_endpoint_says_why_gemini_refused_and_logs_it_without_the_key(
        int status, string googleStatus, string message, string expected)
    {
        var apiKey = $"AIzaSy-test-{Guid.NewGuid():N}";
        factory.Gemini.RejectKey(apiKey, status, googleStatus, message);
        var logCapture = new LogCapture();
        var host = StartHost(logCapture);
        using var client = await CreateAuthorizedClientAsync(host);

        var result = await (await client.PostJsonAsync(TestKeyUri, new TestLocalAiKeyRequest(apiKey))).ReadJsonAsync<TestLocalAiKeyResponse>();

        Assert.False(result.Ok);
        Assert.Equal(expected, result.Status);
        var line = Assert.Single(logCapture.Lines, l => l.Contains("Testing the Gemini key failed", StringComparison.Ordinal));
        Assert.Contains(GeminiFake.Model, line, StringComparison.Ordinal);
        Assert.Contains($"HTTP {status}", line, StringComparison.Ordinal);
        Assert.Contains(googleStatus, line, StringComparison.Ordinal);
        Assert.Contains(message, line, StringComparison.Ordinal);
        Assert.Contains("[key]", line, StringComparison.Ordinal);

        Assert.DoesNotContain(logCapture.Lines, l => l.Contains(apiKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Test_endpoint_reports_an_answer_that_is_not_geminis_as_provider_error()
    {
        var apiKey = $"AIzaSy-test-{Guid.NewGuid():N}";
        factory.Gemini.BreakKey(apiKey, FaultType.EMPTY_RESPONSE);
        var logCapture = new LogCapture();
        var host = StartHost(logCapture);
        using var client = await CreateAuthorizedClientAsync(host);

        var response = await client.PostJsonAsync(TestKeyUri, new TestLocalAiKeyRequest(apiKey));
        var result = await response.ReadJsonAsync<TestLocalAiKeyResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(result.Ok);
        Assert.Equal("provider_error", result.Status);
        Assert.Single(logCapture.Lines, l => l.Contains("not Gemini's", StringComparison.Ordinal) && l.Contains(GeminiFake.Model, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Test_endpoint_reports_no_connection_as_unavailable_and_logs_it()
    {
        var apiKey = $"AIzaSy-test-{Guid.NewGuid():N}";

        // A port nobody listens on: the connection is refused.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var closedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var logCapture = new LogCapture();
        var host = StartHost(logCapture, geminiUrl: $"http://127.0.0.1:{closedPort}");
        using var client = await CreateAuthorizedClientAsync(host);

        var result = await (await client.PostJsonAsync(TestKeyUri, new TestLocalAiKeyRequest(apiKey))).ReadJsonAsync<TestLocalAiKeyResponse>();

        Assert.False(result.Ok);
        Assert.Equal("unavailable", result.Status);
        Assert.Single(logCapture.Lines, l => l.Contains("could not reach Gemini", StringComparison.Ordinal) && l.Contains(GeminiFake.Model, StringComparison.Ordinal));
        Assert.DoesNotContain(logCapture.Lines, l => l.Contains(apiKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Test_endpoint_reports_a_timeout_as_unavailable()
    {
        var apiKey = $"AIzaSy-test-{Guid.NewGuid():N}";
        factory.Gemini.DelayKey(apiKey, TimeSpan.FromSeconds(10));
        var logCapture = new LogCapture();
        var host = StartHost(logCapture, timeoutSeconds: 1);
        using var client = await CreateAuthorizedClientAsync(host);

        var response = await client.PostJsonAsync(TestKeyUri, new TestLocalAiKeyRequest(apiKey));
        var result = await response.ReadJsonAsync<TestLocalAiKeyResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(result.Ok);
        Assert.Equal("unavailable", result.Status);
        Assert.Single(logCapture.Lines, l => l.Contains("could not reach Gemini", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Models_list_only_text_gemini_models_of_the_key_and_the_default_of_each_feature()
    {
        var apiKey = $"AIzaSy-models-{Guid.NewGuid():N}";
        factory.Gemini.ListModels(
            apiKey,
            GeminiFake.ListedModel("gemini-b-flash", thinking: true),
            GeminiFake.ListedModel("gemini-a-pro"),
            GeminiFake.ListedModel("gemini-embedding-001", false, "embedContent"),
            GeminiFake.ListedModel("gemini-b-flash-preview-tts"),
            GeminiFake.ListedModel("gemini-b-flash-image"),
            GeminiFake.ListedModel("imagen-4.0-generate-001", false, "predict"),
            GeminiFake.ListedModel("gemini-a-counter", false, "countTokens"),
            GeminiFake.ListedModel("gemma-3-27b-it"));
        var logCapture = new LogCapture();
        var host = StartHost(logCapture);
        using var client = await CreateAuthorizedClientAsync(host);

        var none = await (await client.GetAsync(new Uri(ModelsUri, UriKind.Relative), Ct)).ReadJsonAsync<LocalAiModelsResponse>();
        Assert.Equal("not_configured", none.Status);
        Assert.Empty(none.Available);
        Assert.Equal(
            [("extraction", GeminiFake.Model, (string?)null), ("tailoring", GeminiFake.TailoringModel, null), ("projects", "gemini-flash-latest", null), ("translation", "gemini-flash-lite-latest", null), ("documents", "gemini-flash-latest", null)],
            none.Features.Select(f => (f.Feature, f.DefaultModel, f.ChosenModel)));

        await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(apiKey));
        var listed = await (await client.GetAsync(new Uri(ModelsUri, UriKind.Relative), Ct)).ReadJsonAsync<LocalAiModelsResponse>();

        Assert.Equal("ok", listed.Status);
        Assert.Equal(["gemini-a-pro", "gemini-b-flash"], listed.Available.Select(m => m.Id));
        Assert.Equal(("Display gemini-b-flash", true), (listed.Available[1].DisplayName, listed.Available[1].Thinking));
        Assert.DoesNotContain(logCapture.Lines, line => line.Contains(apiKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_chosen_model_is_used_at_once_with_its_own_thinking_survives_a_restart_and_goes_back_to_the_default()
    {
        var apiKey = $"AIzaSy-choose-{Guid.NewGuid():N}";
        factory.Gemini.ListModels(apiKey, GeminiFake.ListedModel("gemini-chosen-flash", thinking: true));
        var host = StartHost();
        using (var client = await CreateAuthorizedClientAsync(host))
        {
            await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(apiKey));

            var chosen = await client.PutJsonAsync(ModelsUri, new ChooseLocalAiModelRequest("extraction", "gemini-chosen-flash"));
            Assert.Equal(HttpStatusCode.OK, chosen.StatusCode);
            Assert.Equal("gemini-chosen-flash", (await chosen.ReadJsonAsync<LocalAiModelsResponse>()).Features[0].ChosenModel);
            Assert.True(File.Exists(Path.Combine(_dataDirectory, "server", "ai-models.json")));

            var marker = GeminiFake.NewMarker();
            factory.Gemini.AnswerWith("gemini-chosen-flash", marker, SampleOfferOutput());
            var extracted = await client.PostJsonAsync(ExtractUri, new ExtractOfferRequest($"Offer {marker}"));
            Assert.Equal(HttpStatusCode.OK, extracted.StatusCode);
            var request = Assert.Single(factory.Gemini.RequestsTo("gemini-chosen-flash", marker));
            var generation = request.GetProperty("generationConfig");
            Assert.False(generation.TryGetProperty("thinkingConfig", out _));
            Assert.True(generation.GetProperty("maxOutputTokens").GetInt32() >= 8192);
        }

        await host.DisposeAsync();
        var restarted = StartHost();
        using (var client = await CreateAuthorizedClientAsync(restarted))
        {
            var after = await (await client.GetAsync(new Uri(ModelsUri, UriKind.Relative), Ct)).ReadJsonAsync<LocalAiModelsResponse>();
            Assert.Equal("gemini-chosen-flash", after.Features[0].ChosenModel);

            var reset = await client.PutJsonAsync(ModelsUri, new ChooseLocalAiModelRequest("extraction", null));
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
            Assert.Null((await reset.ReadJsonAsync<LocalAiModelsResponse>()).Features[0].ChosenModel);

            var marker = GeminiFake.NewMarker();
            factory.Gemini.Answer(marker, SampleOfferOutput());
            Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync(ExtractUri, new ExtractOfferRequest($"Offer {marker}"))).StatusCode);
            var request = Assert.Single(factory.Gemini.RequestsTo(GeminiFake.Model, marker));
            Assert.Equal(0, request.GetProperty("generationConfig").GetProperty("thinkingConfig").GetProperty("thinkingBudget").GetInt32());
        }
    }

    [Fact]
    public async Task The_key_test_uses_the_chosen_model_of_extraction()
    {
        var apiKey = $"AIzaSy-test-chosen-{Guid.NewGuid():N}";
        factory.Gemini.ListModels(apiKey, GeminiFake.ListedModel("gemini-tested-flash"));
        var host = StartHost();
        using var client = await CreateAuthorizedClientAsync(host);
        await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(apiKey));
        await client.PutJsonAsync(ModelsUri, new ChooseLocalAiModelRequest("extraction", "gemini-tested-flash"));
        factory.Gemini.AnswerWith("gemini-tested-flash", "Reply with OK.", new { ok = true });

        var result = await (await client.PostJsonAsync(TestKeyUri, new TestLocalAiKeyRequest(null))).ReadJsonAsync<TestLocalAiKeyResponse>();

        Assert.Equal("ok", result.Status);
    }

    [Fact]
    public async Task A_model_the_key_does_not_offer_or_an_unknown_feature_is_refused()
    {
        var apiKey = $"AIzaSy-refuse-{Guid.NewGuid():N}";
        factory.Gemini.ListModels(apiKey, GeminiFake.ListedModel("gemini-offered"));
        var host = StartHost();
        using var client = await CreateAuthorizedClientAsync(host);
        await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(apiKey));

        var unknownModel = await client.PutJsonAsync(ModelsUri, new ChooseLocalAiModelRequest("tailoring", "gemini-not-offered"));
        Assert.Equal(HttpStatusCode.BadRequest, unknownModel.StatusCode);
        Assert.Equal("unknown_ai_model", (await unknownModel.ReadProblemAsync()).Code);

        var embedding = await client.PutJsonAsync(ModelsUri, new ChooseLocalAiModelRequest("tailoring", "gemini-embedding-001"));
        Assert.Equal("unknown_ai_model", (await embedding.ReadProblemAsync()).Code);

        var unknownFeature = await client.PutJsonAsync(ModelsUri, new ChooseLocalAiModelRequest("cooking", "gemini-offered"));
        Assert.Equal(HttpStatusCode.BadRequest, unknownFeature.StatusCode);
        Assert.Equal("unknown_ai_feature", (await unknownFeature.ReadProblemAsync()).Code);

        Assert.False(File.Exists(Path.Combine(_dataDirectory, "server", "ai-models.json")));
    }

    [Fact]
    public async Task Without_a_model_list_nothing_can_be_chosen_but_the_default_can()
    {
        var apiKey = $"AIzaSy-nolist-{Guid.NewGuid():N}";
        factory.Gemini.RejectModelList(apiKey, 403, "PERMISSION_DENIED");
        var logCapture = new LogCapture();
        var host = StartHost(logCapture);
        using var client = await CreateAuthorizedClientAsync(host);
        await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest(apiKey));

        var listed = await (await client.GetAsync(new Uri(ModelsUri, UriKind.Relative), Ct)).ReadJsonAsync<LocalAiModelsResponse>();
        Assert.Equal("invalid_key", listed.Status);

        var chosen = await client.PutJsonAsync(ModelsUri, new ChooseLocalAiModelRequest("extraction", "gemini-anything"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, chosen.StatusCode);
        Assert.Equal("ai_models_unavailable", (await chosen.ReadProblemAsync()).Code);

        Assert.Equal(HttpStatusCode.OK, (await client.PutJsonAsync(ModelsUri, new ChooseLocalAiModelRequest("extraction", GeminiFake.Model))).StatusCode);
        // A failed listing is not kept: each request asks Gemini again (the user may have fixed the key).
        Assert.Contains(logCapture.Lines, line => line.Contains("Listing the Gemini models failed", StringComparison.Ordinal) && line.Contains("[key]", StringComparison.Ordinal));
        Assert.DoesNotContain(logCapture.Lines, line => line.Contains(apiKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_broken_choices_file_means_the_default_models()
    {
        var serverDir = Path.Combine(_dataDirectory, "server");
        Directory.CreateDirectory(serverDir);
        await File.WriteAllTextAsync(Path.Combine(serverDir, "ai-models.json"), "{ not json", Ct);
        var host = StartHost();
        using var client = await CreateAuthorizedClientAsync(host);

        var listed = await (await client.GetAsync(new Uri(ModelsUri, UriKind.Relative), Ct)).ReadJsonAsync<LocalAiModelsResponse>();
        Assert.All(listed.Features, feature => Assert.Null(feature.ChosenModel));

        var marker = GeminiFake.NewMarker();
        factory.Gemini.Answer(marker, SampleOfferOutput());
        await client.PutJsonAsync(SettingsUri, new UpdateLocalAiSettingsRequest("some-key"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync(ExtractUri, new ExtractOfferRequest($"Offer {marker}"))).StatusCode);
    }

    [Fact]
    public async Task Unreadable_gemini_key_file_is_moved_aside_without_breaking_startup()
    {
        var serverDir = Path.Combine(_dataDirectory, "server");
        Directory.CreateDirectory(serverDir);
        await File.WriteAllBytesAsync(Path.Combine(serverDir, "gemini-api.key"), [0xDE, 0xAD, 0xBE, 0xEF], Ct);

        var host = StartHost();
        using var client = await CreateAuthorizedClientAsync(host);

        var settings = await (await client.GetAsync(new Uri(SettingsUri, UriKind.Relative), Ct)).ReadJsonAsync<LocalAiSettingsResponse>();
        Assert.False(settings.Configured);
        Assert.Single(Directory.GetFiles(serverDir, "gemini-api.key.unreadable-*"));
    }

    private sealed class LocalAiHost(
        ApiFactory shared,
        string dataDirectory,
        LogCapture? logCapture,
        int? dailyQuotaOverride,
        int? timeoutSeconds,
        string? geminiUrl)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(LocalEnvironment.EnvironmentName);
            builder.UseSetting("Local:DataDirectory", dataDirectory);
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.UseSetting("ConnectionStrings:jmacdb", shared.DatabaseConnectionString);
            builder.UseSetting("Ai:Gemini:ApiKey", string.Empty);
            builder.UseSetting("Ai:Gemini:BaseUrl", geminiUrl ?? shared.Gemini.Url);
            builder.UseSetting("Ai:Extraction:Provider", "Gemini");
            builder.UseSetting("Ai:Extraction:Model", GeminiFake.Model);
            builder.UseSetting("Ai:Tailoring:Provider", "Gemini");
            builder.UseSetting("Ai:Tailoring:Model", GeminiFake.TailoringModel);
            if (dailyQuotaOverride is { } quota)
            {
                builder.UseSetting("Ai:UserDailyRequestQuota", quota.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (timeoutSeconds is { } timeout)
            {
                builder.UseSetting("Ai:Gemini:TimeoutSeconds", timeout.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (logCapture is not null)
            {
                builder.ConfigureLogging(logging =>
                {
                    logging.SetMinimumLevel(LogLevel.Trace);
                    logging.AddProvider(logCapture);
                });
            }
        }
    }

    private sealed class LogCapture : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyCollection<string> Lines => _lines;

        public ILogger CreateLogger(string categoryName) => new CaptureLogger(categoryName, _lines);

        public void Dispose()
        {
        }

        private sealed class CaptureLogger(string category, ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var message = formatter(state, exception);
                lines.Enqueue($"{logLevel} [{category}] {message} {exception}");
            }
        }
    }
}
