using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Infrastructure;
using NetArchTest.Rules;

namespace Jmac.ArchitectureTests;

/// <summary>
/// The desktop app's logic lives in plain net10.0 libraries: no MAUI there (the MCP server and the tests
/// use them without it), the ViewModels do not reach into the infrastructure, and no client talks to the
/// database directly.
/// </summary>
public sealed class DesktopLayerTests
{
    [Fact]
    public void Desktop_core_knows_neither_maui_nor_the_infrastructure()
    {
        var result = Types.InAssembly(typeof(IAuthService).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny("Microsoft.Maui", "Jmac.Desktop.Infrastructure", "Microsoft.EntityFrameworkCore", "Refit", "Microsoft.Identity.Client")
            .GetResult();

        Assert.True(result.IsSuccessful, "Violating types: " + string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Desktop_infrastructure_does_not_depend_on_maui_or_the_server()
    {
        var result = Types.InAssembly(typeof(DesktopOptions).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny("Microsoft.Maui", "Jmac.Api", "Jmac.Modules", "Jmac.Infrastructure.", "Microsoft.Data.SqlClient", "Microsoft.EntityFrameworkCore.SqlServer")
            .GetResult();

        Assert.True(result.IsSuccessful, "Violating types: " + string.Join(", ", result.FailingTypeNames ?? []));
    }
}
