using System.Security.Cryptography;
using System.Text;
using Jmac.Endpoints;
using Jmac.Modules.Ai;
using Jmac.Modules.Ai.Providers;
using Jmac.SharedKernel.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Jmac.Api.Local;

/// <summary>Public status of the local AI settings: never returns the stored API key.</summary>
public sealed record LocalAiSettingsResponse(bool Configured, int DailyRequestQuota);

/// <summary>Saves or removes (when null/empty) the user's Gemini API key.</summary>
public sealed record UpdateLocalAiSettingsRequest(string? ApiKey);

/// <summary>Tests a candidate Gemini API key (or the currently stored key when null/empty).</summary>
public sealed record TestLocalAiKeyRequest(string? ApiKey);

/// <summary>Outcome of testing a Gemini API key: <c>ok</c>, <c>not_configured</c>, <c>invalid_key</c>, <c>rate_limited</c>, <c>model_unavailable</c> (404), <c>region_unsupported</c>, <c>request_rejected</c> (another 400), <c>provider_error</c> (5xx) or <c>unavailable</c> (no connection).</summary>
public sealed record TestLocalAiKeyResponse(bool Ok, string Status);

/// <summary>
/// Persists the user's Gemini API key in <c>server/gemini-api.key</c> protected by Data Protection (DPAPI on Windows)
/// and serves it to <see cref="IGeminiApiKeyProvider"/> without restarting the API. Never logs the key.
/// </summary>
internal sealed partial class LocalGeminiKeyStore(
    IOptions<LocalOptions> localOptions,
    IOptionsMonitor<AiOptions> aiOptions,
    IDataProtectionProvider dataProtection,
    TimeProvider time,
    ILogger<LocalGeminiKeyStore> logger) : IGeminiApiKeyProvider
{
    public const string ProtectorPurpose = "JustMakeAwsomeCv.Local.GeminiApiKey.v1";
    public const int MaxKeyLength = 512;

    private readonly LocalOptions _options = localOptions.Value;
    private readonly IDataProtector _protector = dataProtection.CreateProtector(ProtectorPurpose);
    private readonly Lock _gate = new();

    private bool _loaded;
    private bool _explicitlyCleared;
    private string? _cachedKey;

    public bool IsConfigured => GetApiKey() is not null;

    public string? GetApiKey()
    {
        lock (_gate)
        {
            if (!_loaded)
            {
                _cachedKey = LoadFromDisk();
                _loaded = true;
            }

            if (_cachedKey is not null)
            {
                return _cachedKey;
            }

            if (!_explicitlyCleared)
            {
                var configured = aiOptions.CurrentValue.Gemini.ApiKey;
                if (!string.IsNullOrWhiteSpace(configured))
                {
                    return configured.Trim();
                }
            }

            return null;
        }
    }

    public void SetApiKey(string? apiKey)
    {
        var normalized = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        lock (_gate)
        {
            Directory.CreateDirectory(_options.ServerDirectory);
            using var fileLock = LocalFileLock.Acquire(_options.KeyInitLockPath);

            if (normalized is null)
            {
                if (File.Exists(_options.GeminiKeyPath))
                {
                    File.Delete(_options.GeminiKeyPath);
                }

                _cachedKey = null;
                _loaded = true;
                _explicitlyCleared = true;
                LogKeyCleared(logger);
                return;
            }

            var protectedBytes = _protector.Protect(Encoding.UTF8.GetBytes(normalized));
            WriteAtomicallyOverwrite(_options.GeminiKeyPath, protectedBytes);
            _cachedKey = normalized;
            _loaded = true;
            _explicitlyCleared = false;
            LogKeyUpdated(logger);
        }
    }

    private string? LoadFromDisk()
    {
        if (!File.Exists(_options.GeminiKeyPath))
        {
            return null;
        }

        try
        {
            var protectedBytes = File.ReadAllBytes(_options.GeminiKeyPath);
            var raw = _protector.Unprotect(protectedBytes);
            var key = Encoding.UTF8.GetString(raw).Trim();
            return string.IsNullOrEmpty(key) ? null : key;
        }
        catch (CryptographicException)
        {
            var backupFile = LocalClientSecretStore.MoveUnreadableAside(_options.GeminiKeyPath, time.GetUtcNow());
            LogUnreadableGeminiKey(logger, backupFile);
            return null;
        }
    }

    private static void WriteAtomicallyOverwrite(string targetPath, byte[] content)
    {
        var directory = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tempPath, content);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Local Gemini API key updated.")]
    private static partial void LogKeyUpdated(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Local Gemini API key removed.")]
    private static partial void LogKeyCleared(ILogger logger);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Local Gemini API key file could not be decrypted; moved aside to {BackupFile}.")]
    private static partial void LogUnreadableGeminiKey(ILogger logger, string backupFile);
}

internal static class LocalAiSettingsExtensions
{
    public static IHostApplicationBuilder AddLocalAiSettings(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSingleton<LocalGeminiKeyStore>();
        builder.Services.AddSingleton<IGeminiApiKeyProvider>(services => services.GetRequiredService<LocalGeminiKeyStore>());
        builder.AddLocalAiModels();
        return builder;
    }

    public static void MapLocalAiSettingsEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var settings = api.MapGroup("/local/settings/ai")
            .WithTags("Local")
            .RequireAuthorization();

        settings.MapGet("/", GetAsync)
            .WithName("GetLocalAiSettings")
            .WithSummary("Returns whether a local Gemini API key is configured and the effective daily quota.");

        settings.MapPut("/", UpdateAsync)
            .WithName("UpdateLocalAiSettings")
            .WithSummary("Stores (protected) or removes the local Gemini API key without restarting the API.");

        settings.MapPost("/test", TestAsync)
            .WithName("TestLocalAiKey")
            .WithSummary("Tests a candidate or stored Gemini API key with a minimal request.");

        api.MapLocalAiModelsEndpoints();
    }

    private static async Task<Ok<LocalAiSettingsResponse>> GetAsync(
        LocalGeminiKeyStore store,
        IOptionsMonitor<AiOptions> aiOptions,
        IAiUserQuota userQuota,
        CancellationToken cancellationToken)
    {
        var quota = aiOptions.CurrentValue.UserDailyRequestQuota
            ?? await userQuota.GetDailyRequestQuotaAsync(cancellationToken);
        return TypedResults.Ok(new LocalAiSettingsResponse(store.IsConfigured, quota));
    }

    private static async Task<Results<Ok<LocalAiSettingsResponse>, ProblemHttpResult>> UpdateAsync(
        UpdateLocalAiSettingsRequest request,
        LocalGeminiKeyStore store,
        IOptionsMonitor<AiOptions> aiOptions,
        IAiUserQuota userQuota,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return TypedResults.Problem(
                detail: "A request body is required.",
                statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "invalid_api_key" });
        }

        if (!string.IsNullOrWhiteSpace(request.ApiKey))
        {
            var trimmed = request.ApiKey.Trim();
            if (trimmed.Length > LocalGeminiKeyStore.MaxKeyLength || trimmed.Any(char.IsControl))
            {
                return TypedResults.Problem(
                    detail: "The API key is invalid.",
                    statusCode: StatusCodes.Status400BadRequest,
                    extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "invalid_api_key" });
            }

            store.SetApiKey(trimmed);
        }
        else
        {
            store.SetApiKey(null);
        }

        var quota = aiOptions.CurrentValue.UserDailyRequestQuota
            ?? await userQuota.GetDailyRequestQuotaAsync(cancellationToken);
        return TypedResults.Ok(new LocalAiSettingsResponse(store.IsConfigured, quota));
    }

    private static async Task<Ok<TestLocalAiKeyResponse>> TestAsync(
        TestLocalAiKeyRequest? request,
        LocalGeminiKeyStore store,
        IGeminiKeyTester tester,
        CancellationToken cancellationToken)
    {
        var candidate = !string.IsNullOrWhiteSpace(request?.ApiKey)
            ? request.ApiKey.Trim()
            : store.GetApiKey();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return TypedResults.Ok(new TestLocalAiKeyResponse(false, "not_configured"));
        }

        if (candidate.Length > LocalGeminiKeyStore.MaxKeyLength || candidate.Any(char.IsControl))
        {
            return TypedResults.Ok(new TestLocalAiKeyResponse(false, "invalid_key"));
        }

        var result = await tester.TestAsync(candidate, cancellationToken);
        return TypedResults.Ok(new TestLocalAiKeyResponse(result.Ok, result.Status));
    }
}
