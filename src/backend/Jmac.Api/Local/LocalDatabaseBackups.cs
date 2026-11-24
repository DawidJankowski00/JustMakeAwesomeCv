using Jmac.Endpoints;
using Jmac.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Jmac.Api.Local;

internal static partial class LocalDatabaseBackups
{
    public static async Task TryEnsureDailyBackupAtStartupAsync(this WebApplication app, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        try
        {
            await app.Services.GetRequiredService<DatabaseBackupService>().EnsureDailyBackupAsync(cancellationToken);
        }
        catch (DatabaseBackupException ex)
        {
            LogDailyStartupBackupFailed(app.Logger, ex);
        }
    }

    public static void MapLocalBackupEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var backups = api.MapGroup("/local/backups")
            .RequireAuthorization(LocalNetwork.OwnerOnlyPolicy)
            .WithTags("Local");

        backups.MapGet(string.Empty, ListBackups)
            .WithName("ListLocalDatabaseBackups")
            .WithSummary("Lists the SQLite database backups available in the backups folder.");

        backups.MapPost(string.Empty, CreateBackupAsync)
            .WithName("CreateLocalDatabaseBackup")
            .WithSummary("Creates an on-demand SQLite database backup immediately (shares the 7-backup daily retention).");
    }

    private static Ok<IReadOnlyList<DatabaseBackupInfo>> ListBackups(DatabaseBackupService backupService) =>
        TypedResults.Ok(backupService.ListBackups());

    private static async Task<Results<Created<DatabaseBackupInfo>, ProblemHttpResult>> CreateBackupAsync(
        DatabaseBackupService backupService,
        CancellationToken cancellationToken)
    {
        try
        {
            var backup = await backupService.CreateDailyBackupAsync(cancellationToken);
            return TypedResults.Created((string?)null, backup);
        }
        catch (DatabaseBackupException ex)
        {
            return TypedResults.Problem(
                detail: ex.Message,
                statusCode: StatusCodes.Status500InternalServerError,
                extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "database_backup_failed" });
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Daily SQLite database backup failed at startup; the API will continue starting without a fresh backup.")]
    private static partial void LogDailyStartupBackupFailed(ILogger logger, Exception exception);
}
