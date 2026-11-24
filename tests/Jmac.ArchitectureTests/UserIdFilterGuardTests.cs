using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Ai;
using Jmac.Modules.Cv;
using Jmac.Modules.Identity;
using Jmac.Modules.Offers;
using Jmac.Modules.Profile;
using Jmac.Modules.Sync;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;

namespace Jmac.ArchitectureTests;

/// <summary>
/// Because SQLite has no row-level security, the EF Core <c>UserId</c> global query filter is the sole
/// data-isolation boundary. These tests ensure every user-owned entity keeps that filter and that
/// <c>IgnoreQueryFilters()</c> is restricted to a reviewed allowlist.
/// </summary>
public sealed partial class UserIdFilterGuardTests
{
    private static readonly Assembly[] ModuleAssemblies =
    [
        typeof(IdentityModule).Assembly,
        typeof(OffersModule).Assembly,
        typeof(ProfileModule).Assembly,
        typeof(CvModule).Assembly,
        typeof(SyncModule).Assembly,
        typeof(AiModule).Assembly,
    ];

    /// <summary>
    /// Every source file under <c>src/</c> allowed to call <c>IgnoreQueryFilters()</c>, with the reason.
    /// Every query in these files must filter explicitly by <c>UserId</c>.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> IgnoreQueryFiltersAllowlist =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["src/backend/Jmac.Modules.Offers/Features/OfferEndpoints.cs"] =
                "Checks client-supplied offer IDs against soft-deleted offers of the same user (filters explicitly by o.UserId == userId).",
            ["src/backend/Jmac.Modules.Offers/Features/OffersSyncSource.cs"] =
                "Reads soft-deleted tombstones for incremental sync of one user (every query filters explicitly by UserId == userId).",
        };

    [Fact]
    public void Every_user_owned_entity_in_every_module_dbcontext_has_a_current_user_query_filter()
    {
        var contextTypes = ModuleAssemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: false, IsClass: true } && typeof(DbContext).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(contextTypes);

        var currentUser = new StubCurrentUser(Guid.NewGuid());
        var checkedUserOwnedEntities = 0;
        var violations = new List<string>();

        foreach (var contextType in contextTypes)
        {
            if (!typeof(ModuleDbContext).IsAssignableFrom(contextType))
            {
                violations.Add($"{contextType.FullName} does not inherit from {nameof(ModuleDbContext)}.");
            }

            using var context = CreateContext(contextType, currentUser);
            foreach (var entityType in context.Model.GetEntityTypes())
            {
                var isUserOwned = typeof(IUserOwned).IsAssignableFrom(entityType.ClrType);
                if (!isUserOwned && entityType.FindProperty(nameof(IUserOwned.UserId)) is not null)
                {
                    violations.Add($"{contextType.Name}.{entityType.ClrType.Name} defines a UserId property but does not implement {nameof(IUserOwned)}.");
                    continue;
                }

                if (!isUserOwned)
                {
                    continue;
                }

                checkedUserOwnedEntities++;
                var filters = entityType.GetDeclaredQueryFilters()
                    .Select(f => f.Expression)
                    .OfType<LambdaExpression>()
                    .ToList();

                if (filters.Count == 0 || !filters.Any(ComparesUserIdToCurrentUser))
                {
                    violations.Add($"{contextType.Name}.{entityType.ClrType.Name} is missing a top-level UserId == CurrentUserId query filter.");
                }
            }
        }

        Assert.True(checkedUserOwnedEntities >= 10, $"Expected at least 10 IUserOwned entities across modules, found {checkedUserOwnedEntities}.");
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Query_filter_checker_accepts_top_level_conjuncts_and_rejects_disjunctions_or_self_comparisons()
    {
        var options = new DbContextOptionsBuilder<ProbeDbContext>().UseSqlite("Data Source=:memory:").Options;
        using var context = new ProbeDbContext(options, new StubCurrentUser(Guid.NewGuid()));

        var entityParam = Expression.Parameter(typeof(ProbeEntity), "e");
        var entityUserId = Expression.Convert(Expression.Property(entityParam, nameof(ProbeEntity.UserId)), typeof(Guid?));
        var contextCurrentUserId = Expression.Property(Expression.Constant(context), "CurrentUserId");
        var userEqualsCurrent = Expression.Equal(entityUserId, contextCurrentUserId);
        var notDeleted = Expression.Equal(
            Expression.Property(entityParam, nameof(ProbeEntity.DeletedAt)),
            Expression.Constant(null, typeof(DateTimeOffset?)));
        var isDeleted = Expression.Not(notDeleted);

        // Plain equality: e => (Guid?)e.UserId == context.CurrentUserId
        Assert.True(ComparesUserIdToCurrentUser(Expression.Lambda(userEqualsCurrent, entityParam)));

        // Top-level AndAlso chain: e => (Guid?)e.UserId == context.CurrentUserId && e.DeletedAt == null
        Assert.True(ComparesUserIdToCurrentUser(Expression.Lambda(Expression.AndAlso(userEqualsCurrent, notDeleted), entityParam)));
        Assert.True(ComparesUserIdToCurrentUser(Expression.Lambda(Expression.AndAlso(notDeleted, userEqualsCurrent), entityParam)));

        // Disjunction (OrElse) must be refused: e => (Guid?)e.UserId == context.CurrentUserId || e.DeletedAt != null
        Assert.False(ComparesUserIdToCurrentUser(Expression.Lambda(Expression.OrElse(userEqualsCurrent, isDeleted), entityParam)));

        // Negation (Not) must be refused: e => !((Guid?)e.UserId == context.CurrentUserId)
        Assert.False(ComparesUserIdToCurrentUser(Expression.Lambda(Expression.Not(userEqualsCurrent), entityParam)));

        // Conditional must be refused: e => e.DeletedAt == null ? (Guid?)e.UserId == context.CurrentUserId : true
        Assert.False(ComparesUserIdToCurrentUser(Expression.Lambda(Expression.Condition(notDeleted, userEqualsCurrent, Expression.Constant(true)), entityParam)));

        // Comparing against another entity property (e.g. e.UserId == e.Parent.UserId) must be refused.
        var parentUserId = Expression.Property(Expression.Property(entityParam, nameof(ProbeEntity.Parent)), nameof(ProbeEntity.UserId));
        var selfCompare = Expression.Equal(Expression.Property(entityParam, nameof(ProbeEntity.UserId)), parentUserId);
        Assert.False(ComparesUserIdToCurrentUser(Expression.Lambda(selfCompare, entityParam)));
    }

    [Fact]
    public void IgnoreQueryFilters_appears_only_in_allowlisted_source_files()
    {
        foreach (var (path, reason) in IgnoreQueryFiltersAllowlist)
        {
            Assert.False(string.IsNullOrWhiteSpace(reason), $"Allowlist entry '{path}' must document a reason.");
        }

        var repoRoot = FindRepositoryRoot();
        var srcRoot = Path.Combine(repoRoot, "src");
        Assert.True(Directory.Exists(srcRoot), $"Source root not found at '{srcRoot}'.");

        var matchingFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (relative.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                || relative.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var content = File.ReadAllText(file);
            if (IgnoreQueryFiltersCallRegex().IsMatch(content))
            {
                matchingFiles.Add(relative);
            }
        }

        var unexpected = matchingFiles.Where(file => !IgnoreQueryFiltersAllowlist.ContainsKey(file)).Order(StringComparer.Ordinal).ToList();
        var stale = IgnoreQueryFiltersAllowlist.Keys.Where(file => !matchingFiles.Contains(file)).Order(StringComparer.Ordinal).ToList();

        Assert.True(
            unexpected.Count == 0,
            "IgnoreQueryFilters() is not allowed outside the reviewed allowlist: " + string.Join(", ", unexpected));
        Assert.True(
            stale.Count == 0,
            "Remove stale IgnoreQueryFilters allowlist entries that no longer call it: " + string.Join(", ", stale));
    }

    private static DbContext CreateContext(Type contextType, ICurrentUser currentUser)
    {
        var optionsBuilderType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
        var optionsBuilder = (DbContextOptionsBuilder)Activator.CreateInstance(optionsBuilderType)!;
        optionsBuilder.UseSqlite("Data Source=:memory:");
        return (DbContext)Activator.CreateInstance(contextType, optionsBuilder.Options, currentUser)!;
    }

    /// <summary>
    /// Requires the filter to enforce <c>e.UserId == context.CurrentUserId</c> as either the entire body or a
    /// top-level <c>&amp;&amp;</c> conjunct (never nested under <c>||</c>, <c>!</c>, or a conditional).
    /// </summary>
    private static bool ComparesUserIdToCurrentUser(LambdaExpression filter) =>
        filter.Parameters.Count == 1 && HasTopLevelUserIdConjunct(filter.Body, filter.Parameters[0]);

    private static bool HasTopLevelUserIdConjunct(Expression expression, ParameterExpression entityParameter)
    {
        if (expression is BinaryExpression { NodeType: ExpressionType.AndAlso } andAlso)
        {
            return HasTopLevelUserIdConjunct(andAlso.Left, entityParameter)
                || HasTopLevelUserIdConjunct(andAlso.Right, entityParameter);
        }

        if (expression is BinaryExpression { NodeType: ExpressionType.Equal } equal)
        {
            return (IsEntityUserId(equal.Left, entityParameter) && IsContextCurrentUserId(equal.Right))
                || (IsEntityUserId(equal.Right, entityParameter) && IsContextCurrentUserId(equal.Left));
        }

        return false;
    }

    private static bool IsEntityUserId(Expression expression, ParameterExpression entityParameter)
    {
        var unwrapped = UnwrapConvert(expression);
        return unwrapped is MemberExpression member
            && member.Member.Name == nameof(IUserOwned.UserId)
            && member.Expression == entityParameter;
    }

    private static bool IsContextCurrentUserId(Expression expression)
    {
        var unwrapped = UnwrapConvert(expression);
        if (unwrapped is not MemberExpression member || member.Expression is null)
        {
            return false;
        }

        return (member.Member.Name == "CurrentUserId"
                && member.Expression is ConstantExpression { Value: ModuleDbContext })
            || (member.Member.Name == nameof(ICurrentUser.UserId)
                && typeof(ICurrentUser).IsAssignableFrom(member.Expression.Type));
    }

    private static Expression UnwrapConvert(Expression expression)
    {
        while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary)
        {
            expression = unary.Operand;
        }

        return expression;
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "JustMakeAwsomeCv.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException($"Could not locate repository root above '{AppContext.BaseDirectory}'.");
    }

    [GeneratedRegex(@"\bIgnoreQueryFilters\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex IgnoreQueryFiltersCallRegex();

    private sealed class StubCurrentUser(Guid userId) : ICurrentUser
    {
        public Guid? UserId => userId;
    }

    private sealed class ProbeDbContext(DbContextOptions<ProbeDbContext> options, ICurrentUser currentUser)
        : ModuleDbContext(options, currentUser)
    {
        public override string Schema => "probe";
    }

    private sealed record ProbeEntity(Guid UserId, DateTimeOffset? DeletedAt, ProbeEntity? Parent);
}
