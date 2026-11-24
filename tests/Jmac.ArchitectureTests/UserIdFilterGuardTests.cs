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
                if (!typeof(IUserOwned).IsAssignableFrom(entityType.ClrType))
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
                    violations.Add($"{contextType.Name}.{entityType.ClrType.Name} is missing a UserId == CurrentUserId query filter.");
                }
            }
        }

        Assert.True(checkedUserOwnedEntities >= 10, $"Expected at least 10 IUserOwned entities across modules, found {checkedUserOwnedEntities}.");
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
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

    private static bool ComparesUserIdToCurrentUser(LambdaExpression filter)
    {
        if (filter.Parameters.Count != 1)
        {
            return false;
        }

        var finder = new UserIdComparisonFinder(filter.Parameters[0]);
        finder.Visit(filter.Body);
        return finder.Found;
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

    private sealed class UserIdComparisonFinder(ParameterExpression entityParameter) : ExpressionVisitor
    {
        public bool Found { get; private set; }

        protected override Expression VisitBinary(BinaryExpression node)
        {
            if (node.NodeType == ExpressionType.Equal
                && ((IsEntityUserId(node.Left) && IsCurrentUserId(node.Right))
                    || (IsEntityUserId(node.Right) && IsCurrentUserId(node.Left))))
            {
                Found = true;
            }

            return base.VisitBinary(node);
        }

        private bool IsEntityUserId(Expression expression)
        {
            var unwrapped = UnwrapConvert(expression);
            return unwrapped is MemberExpression member
                && member.Member.Name == nameof(IUserOwned.UserId)
                && member.Expression == entityParameter;
        }

        private static bool IsCurrentUserId(Expression expression)
        {
            var unwrapped = UnwrapConvert(expression);
            return unwrapped is MemberExpression member
                && member.Member.Name is "CurrentUserId" or nameof(ICurrentUser.UserId)
                && member.Expression is not null;
        }

        private static Expression UnwrapConvert(Expression expression)
        {
            while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary)
            {
                expression = unary.Operand;
            }

            return expression;
        }
    }
}
