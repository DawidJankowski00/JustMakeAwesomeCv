using Jmac.SharedKernel.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Infrastructure.Persistence;

/// <summary>
/// Text search in SQL by the <see cref="SearchText.Fold"/> rule: <c>jmac_fold(column) LIKE pattern</c>, with the
/// function registered on every connection (<see cref="Interceptors.SqliteFunctionsInterceptor"/>).
/// </summary>
public static class SqlSearch
{
    /// <summary>The SQL name of the folding function.</summary>
    public const string FoldFunction = "jmac_fold";

    /// <summary>The escape character of <see cref="ContainsPattern"/> and <see cref="PrefixPattern"/>.</summary>
    public const string Escape = "\\";

    /// <summary>Folds the column in SQL (EF Core translates the call; it never runs in .NET).</summary>
    public static string? Fold(string? value) =>
        throw new InvalidOperationException($"{nameof(Fold)} runs only inside a database query.");

    /// <summary>A <c>LIKE</c> pattern matching values that contain the folded <paramref name="term"/> literally.</summary>
    public static string ContainsPattern(string term) => $"%{EscapeLike(SearchText.Fold(term))}%";

    /// <summary>A <c>LIKE</c> pattern matching values that start with the folded <paramref name="term"/> literally.</summary>
    public static string PrefixPattern(string term) => $"{EscapeLike(SearchText.Fold(term))}%";

    /// <summary>Maps <see cref="Fold"/> to the SQL function in a model.</summary>
    public static void Map(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDbFunction(typeof(SqlSearch).GetMethod(nameof(Fold))!).HasName(FoldFunction);
    }

    /// <summary>Registers the folding function on an open connection.</summary>
    public static void Register(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        connection.CreateFunction(FoldFunction, (string? value) => value is null ? null : SearchText.Fold(value), isDeterministic: true);
    }

    private static string EscapeLike(string value) =>
        value.Replace(Escape, Escape + Escape, StringComparison.Ordinal)
            .Replace("%", Escape + "%", StringComparison.Ordinal)
            .Replace("_", Escape + "_", StringComparison.Ordinal);
}
