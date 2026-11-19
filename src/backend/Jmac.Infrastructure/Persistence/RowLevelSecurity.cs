namespace Jmac.Infrastructure.Persistence;

/// <summary>
/// SQL for the row-level security policy. Rows are visible and writable only when their <c>UserId</c>
/// equals <c>SESSION_CONTEXT('UserId')</c> (set by <see cref="Interceptors.SessionContextInterceptor"/>).
/// Members of <c>db_owner</c> (the migration identity, local development) bypass the policy.
/// The policy is rebuilt after every migration run, so new tables with a <c>UserId</c> column are covered
/// automatically.
/// </summary>
public static class RowLevelSecurity
{
    public const string PolicyName = "rls.UserPolicy";

    /// <summary>
    /// Azure SQL Database uses read committed snapshot isolation by default; local SQL Server does not. Enabling
    /// it keeps development and tests consistent with production (readers do not block on writers).
    /// </summary>
    public const string EnableReadCommittedSnapshotSql = """
        IF (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = DB_NAME()) = 0
            ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
        """;

    public const string DropPolicySql =
        "IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'UserPolicy' AND SCHEMA_NAME(schema_id) = N'rls') DROP SECURITY POLICY rls.UserPolicy;";

    public const string CreateSchemaSql =
        "IF SCHEMA_ID(N'rls') IS NULL EXEC (N'CREATE SCHEMA rls');";

    public const string CreateFunctionSql = """
        CREATE OR ALTER FUNCTION rls.fn_UserAccess(@UserId uniqueidentifier)
        RETURNS TABLE
        WITH SCHEMABINDING
        AS
        RETURN
            SELECT 1 AS Allowed
            WHERE @UserId = CAST(SESSION_CONTEXT(N'UserId') AS uniqueidentifier)
               OR IS_MEMBER(N'db_owner') = 1;
        """;

    public const string CreatePolicySql = """
        DECLARE @predicates nvarchar(max);

        SELECT @predicates = STRING_AGG(CONVERT(nvarchar(max),
                   N'ADD FILTER PREDICATE rls.fn_UserAccess(UserId) ON ' + QUOTENAME(s.name) + N'.' + QUOTENAME(t.name)
                 + N', ADD BLOCK PREDICATE rls.fn_UserAccess(UserId) ON ' + QUOTENAME(s.name) + N'.' + QUOTENAME(t.name) + N' AFTER INSERT'
                 + N', ADD BLOCK PREDICATE rls.fn_UserAccess(UserId) ON ' + QUOTENAME(s.name) + N'.' + QUOTENAME(t.name) + N' AFTER UPDATE'),
                 N', ')
        FROM sys.tables AS t
        JOIN sys.schemas AS s ON s.schema_id = t.schema_id
        JOIN sys.columns AS c ON c.object_id = t.object_id AND c.name = N'UserId'
        JOIN sys.types AS ty ON ty.user_type_id = c.user_type_id AND ty.name = N'uniqueidentifier'
        WHERE s.name NOT IN (N'dbo', N'rls', N'sys');

        IF @predicates IS NOT NULL
        BEGIN
            DECLARE @sql nvarchar(max) = N'CREATE SECURITY POLICY rls.UserPolicy ' + @predicates + N' WITH (STATE = ON);';
            EXEC sp_executesql @sql;
        END
        """;
}
