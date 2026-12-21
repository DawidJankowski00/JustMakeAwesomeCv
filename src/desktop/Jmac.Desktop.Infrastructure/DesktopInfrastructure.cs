using System.Text.Json;
using System.Text.Json.Serialization;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Import;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Api;
using Jmac.Desktop.Infrastructure.Auth;
using Jmac.Desktop.Infrastructure.Files;
using Jmac.Desktop.Infrastructure.Import;
using Jmac.Desktop.Infrastructure.Local;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Refit;

namespace Jmac.Desktop.Infrastructure;

/// <summary>The API's JSON (camelCase, enums as strings), generated at build time: no reflection, trimming-safe.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(MeDto))]
[JsonSerializable(typeof(DevTokenRequestDto))]
[JsonSerializable(typeof(DevTokenDto))]
[JsonSerializable(typeof(LocalTokenRequestDto))]
[JsonSerializable(typeof(UpdateOwnerDto))]
[JsonSerializable(typeof(LocalTokenDto))]
[JsonSerializable(typeof(List<StageDto>))]
[JsonSerializable(typeof(PageDto<OfferSummary>))]
[JsonSerializable(typeof(OfferDetailsDto))]
[JsonSerializable(typeof(List<TimelineEntryDto>))]
[JsonSerializable(typeof(CreateOfferDto))]
[JsonSerializable(typeof(ChangeStageDto))]
[JsonSerializable(typeof(AppendNoteDto))]
[JsonSerializable(typeof(SetOfferCvDto))]
[JsonSerializable(typeof(ReminderDto))]
[JsonSerializable(typeof(CreateReminderDto))]
[JsonSerializable(typeof(DuplicateCheck))]
[JsonSerializable(typeof(ChangesDto))]
[JsonSerializable(typeof(RequestUploadDto))]
[JsonSerializable(typeof(UploadUrlDto))]
[JsonSerializable(typeof(DownloadUrlDto))]
[JsonSerializable(typeof(FileDto))]
[JsonSerializable(typeof(FolderDto))]
[JsonSerializable(typeof(FolderChangeDto))]
[JsonSerializable(typeof(CreateFolderDto))]
[JsonSerializable(typeof(OfferFoldersDto))]
[JsonSerializable(typeof(List<FileDto>))]
[JsonSerializable(typeof(List<CvSummaryDto>))]
[JsonSerializable(typeof(List<CvVersionDto>))]
[JsonSerializable(typeof(CvDto))]
[JsonSerializable(typeof(EditableCvDto))]
[JsonSerializable(typeof(EditCvDto))]
[JsonSerializable(typeof(EditedCvDto))]
[JsonSerializable(typeof(ProfileDto))]
[JsonSerializable(typeof(EditProfileDto))]
[JsonSerializable(typeof(GitHubRepositories))]
[JsonSerializable(typeof(GitHubDraftDto))]
[JsonSerializable(typeof(GitHubProposalDto))]
[JsonSerializable(typeof(ProposalsInbox))]
[JsonSerializable(typeof(ProposalSettingsModel))]
[JsonSerializable(typeof(UpdateProposalSettingsDto))]
[JsonSerializable(typeof(ProposeFromGitHubDto))]
[JsonSerializable(typeof(ProposeFromGitHubResult))]
[JsonSerializable(typeof(ProfileProposalItem))]
[JsonSerializable(typeof(ApproveProposalInput))]
[JsonSerializable(typeof(ApproveAllNewResult))]
[JsonSerializable(typeof(TranslateRequestDto))]
[JsonSerializable(typeof(DocumentTextDto))]
[JsonSerializable(typeof(DocumentRequestDto))]
[JsonSerializable(typeof(DocumentEntriesDto))]
[JsonSerializable(typeof(DocumentOutputDto))]
[JsonSerializable(typeof(ProposeFromDocumentResult))]
[JsonSerializable(typeof(TranslationResponseDto))]
[JsonSerializable(typeof(ValidateTranslationDto))]
[JsonSerializable(typeof(ReplaceSkillsDto))]
[JsonSerializable(typeof(List<EditSkillDto>))]
[JsonSerializable(typeof(List<CatalogSkill>))]
[JsonSerializable(typeof(ExperienceDto))]
[JsonSerializable(typeof(ProjectDto))]
[JsonSerializable(typeof(CertificationDto))]
[JsonSerializable(typeof(EducationDto))]
[JsonSerializable(typeof(LanguageDto))]
[JsonSerializable(typeof(SetMasterDto))]
[JsonSerializable(typeof(CvPdfDto))]
[JsonSerializable(typeof(CreateCvDto))]
[JsonSerializable(typeof(CreatedCvDto))]
[JsonSerializable(typeof(TailorRequestDto))]
[JsonSerializable(typeof(TailoringMatchDto))]
[JsonSerializable(typeof(IReadOnlyList<CvDraft>))]
[JsonSerializable(typeof(GenerateCvDto))]
[JsonSerializable(typeof(GeneratedCvDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.Ai.ExtractRequestDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.Ai.ExtractionDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.Ai.ExtractionPromptDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.Ai.ValidateExtractionDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.Ai.LocalAiSettingsDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.Ai.UpdateLocalAiSettingsDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.Ai.TestLocalAiKeyDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.Ai.TestLocalAiKeyResultDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.Ai.LocalAiModelsDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.Ai.ChooseLocalAiModelDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.LocalApi.LocalClientRequestDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.LocalApi.LocalTicketDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.LocalApi.LocalPairingCodeDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.LocalApi.LocalClientDto))]
[JsonSerializable(typeof(IReadOnlyList<Jmac.Desktop.Infrastructure.LocalApi.LocalClientDto>))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.LocalApi.SignOutEverywhereDto))]
[JsonSerializable(typeof(Jmac.Desktop.Infrastructure.LocalApi.LocalBackupDto))]
[JsonSerializable(typeof(IReadOnlyList<Jmac.Desktop.Infrastructure.LocalApi.LocalBackupDto>))]
internal sealed partial class JmacApiJsonContext : JsonSerializerContext;

internal static class JmacApiSettings
{
    public static RefitSettings Refit { get; } = RefitSettings.ForJsonContext(JmacApiJsonContext.Default);
}

/// <summary>Registers the desktop infrastructure: local database, settings, sign-in and the API client.</summary>
public static class DesktopInfrastructure
{
    public const string DatabaseFileName = "jmac.db";

    public static IServiceCollection AddDesktopInfrastructure(this IServiceCollection services, DesktopOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.DataDirectory))
        {
            throw new ArgumentException("The data directory is required.", nameof(options));
        }

        Directory.CreateDirectory(options.DataDirectory);
        services.AddSingleton(options);
        services.AddSingleton(TimeProvider.System);

        services.AddDbContextFactory<LocalDbContext>(db =>
            db.UseSqlite($"Data Source={Path.Combine(options.DataDirectory, DatabaseFileName)}"));
        services.AddSingleton<ISettingsStore, SqliteSettingsStore>();
        services.AddSingleton(provider => new SettingsService(provider.GetRequiredService<ISettingsStore>(), options.ApiBaseUrl, options.DefaultWorkingFolder, options.WebBaseUrl));
        services.AddSingleton<Jmac.Desktop.Core.Local.LocalPortSettings>();
        services.AddSingleton<Jmac.Desktop.Core.Local.PendingWebApp>();

        services.AddSingleton(new ApiEndpoint(options.ApiBaseUrl));
        if (options.LocalEdition)
        {
            LocalApi.LocalApiHostExtensions.AddLocalApiHost(services, new LocalApi.LocalApiOptions
            {
                DataDirectory = options.DataDirectory,
                Port = options.LocalApiPort,
                ExecutablePath = options.LocalApiExecutable,
            });
            services.AddSingleton<Jmac.Desktop.Core.Local.ILocalApi, LocalApi.LocalApiService>();
            services.AddSingleton<Jmac.Desktop.Core.Local.ILocalDataManager, LocalApi.LocalDataManager>();
        }
        else
        {
            services.AddSingleton<Jmac.Desktop.Core.Local.ILocalApi, LocalApi.NoLocalApi>();
        }

        services.AddSingleton<Jmac.Desktop.Core.Local.IWindowsAutoStart, LocalApi.WindowsAutoStart>();
        services.AddSingleton<Jmac.Desktop.Core.Local.IExtensionSetup, LocalApi.ExtensionSetup>();

        services.AddSingleton<AuthService>();
        services.AddSingleton<IAuthService>(provider => provider.GetRequiredService<AuthService>());
        services.AddTransient<AccessTokenHandler>();

        services.AddHttpClient(AuthService.AnonymousClient, ConfigureBaseAddress).AddResilience();
        services.AddRefitGeneratedClient<IJmacApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        services.AddTransient<IUserClient, UserClient>();
        services.AddRefitGeneratedClient<LocalApi.ILocalAdminApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        services.AddTransient<Jmac.Desktop.Core.Local.ILocalAdminClient, LocalApi.LocalAdminClient>();

        services.AddRefitGeneratedClient<IOffersApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        services.AddRefitGeneratedClient<IOfferCvPdfApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(60))
            .AddHttpMessageHandler<AccessTokenHandler>();
        services.AddTransient<IOfferClient, OfferClient>();
        services.AddTransient<IOfferHistory, OfferClient>();
        services.AddSingleton<IOfferStore, OfferStore>();
        services.AddSingleton<IPendingChanges, PendingChangeStore>();
        services.AddSingleton<IReminderStore, ReminderStore>();
        services.AddRefitGeneratedClient<ISyncApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        services.AddTransient<ISyncFeed, SyncFeed>();

        // Offer files: the API for metadata, storage links for the content (a client without the access token).
        services.AddRefitGeneratedClient<IFilesApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        // Its addresses carry a signature: never logged.
        services.AddHttpClient(FilesClient.StorageClient, client => client.Timeout = TimeSpan.FromMinutes(5)).RemoveAllLoggers();
        services.AddTransient<FilesClient>();
        services.AddSingleton<IRecycleBin>(new TrashFolderRecycleBin(Path.Combine(options.DataDirectory, "trash")));
        services.AddSingleton<WorkingFolderSync>();
        services.AddSingleton<IFileSync>(provider => provider.GetRequiredService<WorkingFolderSync>());
        services.AddSingleton<IOfferFiles>(provider => provider.GetRequiredService<WorkingFolderSync>());
        services.AddSingleton<WorkingFolderWatcher>();

        // CVs: the main ones, their PDFs (kept here once printed) and the import of the old app.
        services.AddRefitGeneratedClient<ICvApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        services.AddTransient<ICvClient, CvClient>();

        // Changes of chosen places of a CV (through the MCP server); every request has a key, so a repeated one changes nothing twice.
        services.AddRefitGeneratedClient<ICvEditApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        services.AddTransient<ICvEditClient, CvEditClient>();

        // The profile library (read by the MCP server for Claude; not kept on this computer).
        services.AddRefitGeneratedClient<IProfileApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        services.AddTransient<Jmac.Desktop.Core.Profile.IProfileClient, ProfileClient>();

        // Editing it: only reading is tried again (the API has no idempotency keys here, so a repeated request could add an
        // entry twice).
        services.AddRefitGeneratedClient<IProfileEditApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience(retryChanges: false);
        services.AddTransient<IProfileEditClient, ProfileEditClient>();
        services.AddTransient<ProfileEditor>();

        services.AddRefitGeneratedClient<IProfileProposalsApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(180))
            .AddHttpMessageHandler<AccessTokenHandler>();
        services.AddTransient<IProfileProposalsClient, ProfileProposalsClient>();

        // Projects from repositories. Nothing is tried again by itself: a limit (GitHub's or the AI's) is told to the user at
        // once, and a model's answer may take a while.
        services.AddRefitGeneratedClient<IGitHubApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(100))
            .AddHttpMessageHandler<AccessTokenHandler>();
        services.AddTransient<Jmac.Desktop.Core.Ai.ILocalModel, Jmac.Desktop.Infrastructure.Ai.ClaudeCode>();
        services.AddTransient<IGitHubProjects, GitHubProjectsClient>();

        // The other language of profile texts: never tried again by itself (the AI's limit is told at once).
        services.AddRefitGeneratedClient<ITranslationApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(100))
            .AddHttpMessageHandler<AccessTokenHandler>();
        services.AddTransient<IProfileTranslator, ProfileTranslatorClient>();

        services.AddRefitGeneratedClient<IProfileDocumentsApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(180))
            .AddHttpMessageHandler<AccessTokenHandler>();
        services.AddTransient<IProfileDocuments, ProfileDocumentsClient>();
        // One store for the app: it lets one download of a version run at a time.
        services.AddSingleton<ICvPdfs, CvPdfCache>();
        services.AddTransient<MainCvs>();
        services.AddTransient<IOldOffersImporter, OffersAdminImporter>();

        // Reminders to follow up, the match of an offer (the server's AI) and the web app's pages.
        services.AddRefitGeneratedClient<IAiApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        services.AddTransient<IOfferMatching, MatchClient>();

        // CV drafts and generated CVs (through the MCP server): no retries, so none is ever saved twice.
        services.AddRefitGeneratedClient<ICvDraftApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>();
        services.AddTransient<ICvDraftClient, CvDraftClient>();
        services.AddTransient<IGeneratedCvClient, CvDraftClient>();
        services.AddSingleton<FollowUps>();
        services.AddSingleton<WebApp>();

        // Reading offers with the AI: the server's (default) or Claude Code on this computer (the API gives the prompt
        // and checks the answer either way).
        services.AddRefitGeneratedClient<Jmac.Desktop.Infrastructure.Ai.IExtractionApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        services.AddRefitGeneratedClient<Jmac.Desktop.Infrastructure.Ai.ILocalAiSettingsApi>(JmacApiSettings.Refit)
            .ConfigureHttpClient(ConfigureBaseAddress)
            .AddHttpMessageHandler<AccessTokenHandler>()
            .AddResilience();
        services.AddTransient<Jmac.Desktop.Core.Ai.IGeminiKeyClient, Jmac.Desktop.Infrastructure.Ai.LocalAiSettingsClient>();
        services.AddTransient<Jmac.Desktop.Core.Ai.IGeminiModelClient, Jmac.Desktop.Infrastructure.Ai.LocalAiSettingsClient>();
        services.AddTransient<Jmac.Desktop.Core.ViewModels.GeminiModelsViewModel>();
        services.AddSingleton<Jmac.Desktop.Core.Ai.AiSettings>();
        services.AddSingleton<Jmac.Desktop.Infrastructure.Ai.ICliRunner, Jmac.Desktop.Infrastructure.Ai.ProcessCliRunner>();
        services.AddTransient<Jmac.Desktop.Infrastructure.Ai.ServerOfferReader>();
        services.AddTransient<Jmac.Desktop.Core.Ai.ILocalAi, Jmac.Desktop.Infrastructure.Ai.ClaudeCode>();
        services.AddTransient(provider => new Jmac.Desktop.Core.Ai.OfferAi(
            provider.GetRequiredService<Jmac.Desktop.Core.Ai.AiSettings>(),
            provider.GetRequiredService<Jmac.Desktop.Infrastructure.Ai.ServerOfferReader>(),
            provider.GetRequiredService<Jmac.Desktop.Core.Ai.ILocalAi>()));
        // Updates of the installed app (one checker for the settings page and the banner).
        services.AddSingleton<Jmac.Desktop.Core.Updates.IAppUpdates, Jmac.Desktop.Infrastructure.Updates.VelopackUpdates>();
        services.AddSingleton<Jmac.Desktop.Core.Updates.UpdateSettings>();
        services.AddSingleton<Jmac.Desktop.Core.Updates.AppUpdater>();
        // The version of every part, for the settings page.
        services.AddTransient<Jmac.Desktop.Core.Updates.IInstalledParts, Jmac.Desktop.Infrastructure.Updates.InstalledParts>();
        // One sync engine for the app: it lets one sync run at a time, here and across the processes using this data (the
        // desktop app and the MCP server).
        services.AddSingleton<ILocalLocks>(new FileLocks(options.DataDirectory));
        services.AddSingleton<OfferSync>();
        services.AddSingleton<LocalAccountData>();

        // The local MCP server: its switch and call log (the server and the desktop app share them).
        services.AddSingleton<Jmac.Desktop.Core.Mcp.McpSettings>();
        services.AddSingleton<Jmac.Desktop.Core.Mcp.IMcpCallLog, McpCallLogStore>();
        services.AddSingleton<Jmac.Desktop.Core.Mcp.IMcpServerSetup, Jmac.Desktop.Infrastructure.Mcp.McpServerSetup>();

        return services;

        static void ConfigureBaseAddress(IServiceProvider provider, HttpClient client) =>
            client.BaseAddress = provider.GetRequiredService<ApiEndpoint>().BaseUrl;
    }

    /// <summary>Creates or updates the local database (at start-up, before anything reads it).</summary>
    public static async Task MigrateLocalDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        await using var db = await services.GetRequiredService<IDbContextFactory<LocalDbContext>>().CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>
    /// The API scales to zero in Azure: the first request after a quiet period may take a while, so one
    /// attempt may last 30 s and the whole call a minute, with retries for a server that is starting.
    /// </summary>
    private static void AddResilience(this IHttpClientBuilder builder, bool retryChanges = true) =>
        builder.AddStandardResilienceHandler(resilience =>
        {
            resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(30);
            resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(65);
            resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(60);
            if (!retryChanges)
            {
                resilience.Retry.DisableForUnsafeHttpMethods();
            }
        });
}
