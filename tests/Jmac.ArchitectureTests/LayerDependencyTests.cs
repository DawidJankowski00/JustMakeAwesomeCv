using Jmac.Infrastructure.Persistence;
using Jmac.SharedKernel;
using NetArchTest.Rules;
using ArchTestResult = NetArchTest.Rules.TestResult;

namespace Jmac.ArchitectureTests;

public sealed class LayerDependencyTests
{
    [Fact]
    public void SharedKernel_has_no_dependency_on_infrastructure_web_or_data_access()
    {
        var result = Types.InAssembly(typeof(IIdGenerator).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny("Jmac.Infrastructure", "Jmac.Api", "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_the_api_host()
    {
        var result = Types.InAssembly(typeof(JmacDbContext).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny("Jmac.Api", "Microsoft.AspNetCore")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    private static string Describe(ArchTestResult result) =>
        "Violating types: " + string.Join(", ", result.FailingTypeNames ?? []);
}
