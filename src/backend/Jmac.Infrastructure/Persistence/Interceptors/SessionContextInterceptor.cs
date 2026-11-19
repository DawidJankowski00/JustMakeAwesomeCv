using System.Data.Common;
using Jmac.SharedKernel.Users;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Jmac.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Stores the current user ID in SQL Server <c>SESSION_CONTEXT</c> whenever a connection opens. The
/// row-level security policy compares every <c>UserId</c> column with this value, so a bug in a query
/// filter cannot expose another user's data. Pooled connections are reset by SQL Server before reuse.
/// </summary>
public sealed class SessionContextInterceptor(ICurrentUser currentUser) : DbConnectionInterceptor
{
    public const string UserIdKey = "UserId";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(connection);
        using var command = CreateCommand(connection);
        command?.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = CreateCommand(connection);
        if (command is not null)
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private DbCommand? CreateCommand(DbConnection connection)
    {
        if (currentUser.UserId is not { } userId)
        {
            return null;
        }

        var command = connection.CreateCommand();
        command.CommandText = "EXEC sp_set_session_context @key = @key, @value = @value, @read_only = 1;";
        command.Parameters.Add(new SqlParameter("@key", System.Data.SqlDbType.NVarChar, 128) { Value = UserIdKey });
        command.Parameters.Add(new SqlParameter("@value", System.Data.SqlDbType.UniqueIdentifier) { Value = userId });
        return command;
    }
}
