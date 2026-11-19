using System.Net.Http.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Identity.Domain;
using Jmac.Modules.Identity.Features;
using Microsoft.Data.SqlClient;

namespace Jmac.Api.IntegrationTests;

/// <summary>
/// Verifies the database-level protection directly, bypassing the API and EF Core query filters:
/// the application login only sees and writes rows of the user stored in SESSION_CONTEXT.
/// </summary>
public sealed class RowLevelSecurityTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task App_login_sees_only_rows_of_the_session_user()
    {
        var userA = await CreateUserWithSettingsAsync();
        var userB = await CreateUserWithSettingsAsync();

        Assert.Equal(1, await CountSettingsAsync(sessionUser: userA, ownerFilter: userA));
        Assert.Equal(0, await CountSettingsAsync(sessionUser: userB, ownerFilter: userA));
        Assert.Equal(0, await CountSettingsAsync(sessionUser: null, ownerFilter: userA));
    }

    [Fact]
    public async Task App_login_cannot_write_rows_for_another_user()
    {
        var userA = await CreateUserWithSettingsAsync();
        var userB = Guid.CreateVersion7();

        var exception = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsAsync(userA, connection =>
        {
            var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO users.UserSettings (Id, UserId, DefaultCvLanguage, DefaultTemplate, Theme, FolderTemplateJson, CreatedAt, UpdatedAt)
                VALUES (@id, @id, 'pl', 'awesome', 0, '[]', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
                """;
            command.Parameters.AddWithValue("@id", userB);
            return command.ExecuteNonQueryAsync(Ct);
        }));

        Assert.Contains("BLOCK predicate", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Admin_bypasses_the_policy_for_migrations_and_maintenance()
    {
        var userA = await CreateUserWithSettingsAsync();

        await using var connection = new SqlConnection(factory.AdminConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM users.UserSettings WHERE UserId = @user";
        command.Parameters.AddWithValue("@user", userA);

        Assert.Equal(1, (int)(await command.ExecuteScalarAsync(Ct)));
    }

    [Fact]
    public async Task Every_table_with_a_user_id_has_filter_and_block_predicates()
    {
        await using var connection = new SqlConnection(factory.AdminConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.name + N'.' + t.name AS TableName,
                   (SELECT COUNT(*) FROM sys.security_predicates p WHERE p.target_object_id = t.object_id) AS Predicates
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.columns c ON c.object_id = t.object_id AND c.name = N'UserId'
            WHERE s.name NOT IN (N'dbo', N'rls');
            """;
        var tables = new Dictionary<string, int>(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                tables[reader.GetString(0)] = reader.GetInt32(1);
            }
        }

        Assert.True(tables.Count >= 16, $"Only {tables.Count} tables with UserId found.");
        Assert.Contains("offers.Offers", tables.Keys);
        Assert.Contains("cv.CvDocuments", tables.Keys);
        Assert.Contains("sync.IdempotencyKeys", tables.Keys);
        Assert.All(tables, table => Assert.True(table.Value == 3, $"{table.Key} has {table.Value} predicates."));
    }

    private async Task<Guid> CreateUserWithSettingsAsync()
    {
        var client = factory.CreateClientForNewUser();
        var response = await client.PutAsJsonAsync(
            new Uri("/api/v1/me/settings", UriKind.Relative),
            new UpdateSettingsRequest("pl", "awesome", Theme.System, ["CV"], null),
            Ct);
        response.EnsureSuccessStatusCode();
        var me = await response.Content.ReadFromJsonAsync<MeResponse>(HttpJson.Options, Ct);
        return me!.Id;
    }

    private Task<int> CountSettingsAsync(Guid? sessionUser, Guid ownerFilter) =>
        ExecuteAsAsync(sessionUser, async connection =>
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM users.UserSettings WHERE UserId = @owner";
            command.Parameters.AddWithValue("@owner", ownerFilter);
            return (int)(await command.ExecuteScalarAsync(Ct));
        });

    private async Task<T> ExecuteAsAsync<T>(Guid? sessionUser, Func<SqlConnection, Task<T>> action)
    {
        await using var connection = new SqlConnection(factory.AppConnectionString);
        await connection.OpenAsync(Ct);
        if (sessionUser is { } userId)
        {
            await using var context = connection.CreateCommand();
            context.CommandText = "EXEC sp_set_session_context @key = N'UserId', @value = @user, @read_only = 1;";
            context.Parameters.AddWithValue("@user", userId);
            await context.ExecuteNonQueryAsync(Ct);
        }

        return await action(connection);
    }
}
