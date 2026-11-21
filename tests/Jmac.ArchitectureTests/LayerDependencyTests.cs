using System.Reflection;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Ai;
using Jmac.Modules.Cv;
using Jmac.Modules.Identity;
using Jmac.Modules.Offers;
using Jmac.Modules.Profile;
using Jmac.Modules.Sync;
using Jmac.SharedKernel;
using NetArchTest.Rules;
using ArchTestResult = NetArchTest.Rules.TestResult;

namespace Jmac.ArchitectureTests;

public sealed class LayerDependencyTests
{
    /// <summary>All module assemblies; add new modules here.</summary>
    public static TheoryData<string> Modules => new(ModuleAssemblies.Select(a => a.GetName().Name!));

    private static readonly Assembly[] ModuleAssemblies =
    [
        typeof(IdentityModule).Assembly,
        typeof(OffersModule).Assembly,
        typeof(ProfileModule).Assembly,
        typeof(CvModule).Assembly,
        typeof(SyncModule).Assembly,
        typeof(AiModule).Assembly,
    ];

    [Fact]
    public void SharedKernel_has_no_dependency_on_infrastructure_web_or_data_access()
    {
        var result = Types.InAssembly(typeof(IIdGenerator).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny("Jmac.Infrastructure", "Jmac.Api", "Jmac.Modules", "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_the_api_host_modules_or_web()
    {
        var result = Types.InAssembly(typeof(ModuleDbContext).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny("Jmac.Api", "Jmac.Modules", "Microsoft.AspNetCore")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Modules_do_not_reference_each_other(string module)
    {
        var others = ModuleAssemblies.Select(a => a.GetName().Name!).Where(name => name != module).ToArray();
        if (others.Length == 0)
        {
            return;
        }

        var result = Types.InAssembly(ModuleAssemblies.Single(a => a.GetName().Name == module))
            .ShouldNot()
            .HaveDependencyOnAny(others)
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    private static string Describe(ArchTestResult result) =>
        "Violating types: " + string.Join(", ", result.FailingTypeNames ?? []);
}
