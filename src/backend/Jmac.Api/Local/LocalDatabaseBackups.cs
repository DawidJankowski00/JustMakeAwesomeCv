using Jmac.Endpoints;
using Jmac.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Jmac.Api.Local;

internal static class LocalDatabaseBackups
{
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
            .WithSummary("Creates an on-demand SQLite database backup immediately.");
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
}
