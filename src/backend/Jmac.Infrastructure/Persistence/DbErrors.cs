using Microsoft.Data.Sqlite;

namespace Jmac.Infrastructure.Persistence;

/// <summary>Checks of database errors that the modules react to.</summary>
public static class DbErrors
{
    private const int Constraint = 19;
    private const int ConstraintUnique = 2067;
    private const int ConstraintPrimaryKey = 1555;

    /// <summary>A unique index or primary key refused the row (another request saved the same thing first).</summary>
    public static bool IsUniqueViolation(Exception? exception) =>
        exception is SqliteException { SqliteErrorCode: Constraint, SqliteExtendedErrorCode: ConstraintUnique or ConstraintPrimaryKey };
}
