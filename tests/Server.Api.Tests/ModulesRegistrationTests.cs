using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Server.Api.Modules;
using Server.Pricing;

namespace Server.Api.Tests;

public sealed class ModulesRegistrationTests
{
    private static readonly string[] ExpectedModules =
    [
        "Auth",
        "Devices",
        "Sessions",
        "Pricing",
        "Members",
        "Pos",
        "Shifts",
        "Reports",
        "Policies",
        "Updates",
        "Notifications",
        "Audit",
        "Licensing",
    ];

    [Fact]
    public void AllThirteenBlueprintModulesExposeAddAndMapExtensionMethods()
    {
        var assembly = typeof(ModuleRegistrationExtensions).Assembly;

        foreach (var module in ExpectedModules)
        {
            var typeName = $"Server.Api.Modules.{module}.{module}Module";
            var moduleType = assembly.GetType(typeName);
            moduleType.Should().NotBeNull($"modul '{module}' harus menyediakan tipe {typeName}");

            var addMethod = moduleType!.GetMethod(
                $"Add{module}Module",
                BindingFlags.Public | BindingFlags.Static,
                [typeof(IServiceCollection)]);
            addMethod.Should().NotBeNull($"modul '{module}' harus memiliki Add{module}Module(IServiceCollection)");
            addMethod!.ReturnType.Should().Be<IServiceCollection>();

            var mapMethod = moduleType.GetMethod(
                $"Map{module}Endpoints",
                BindingFlags.Public | BindingFlags.Static,
                [typeof(IEndpointRouteBuilder)]);
            mapMethod.Should().NotBeNull($"modul '{module}' harus memiliki Map{module}Endpoints(IEndpointRouteBuilder)");
            mapMethod!.ReturnType.Should().Be<IEndpointRouteBuilder>();
        }
    }

    [Fact]
    public void AllThirteenBlueprintModulesHaveReadmeDocumentation()
    {
        var repoRoot = FindRepoRoot();
        var modulesRoot = Path.Combine(repoRoot, "src", "Server.Api", "Modules");

        foreach (var module in ExpectedModules)
        {
            var readmePath = Path.Combine(modulesRoot, module, "README.md");
            File.Exists(readmePath).Should().BeTrue($"modul '{module}' harus memiliki README.md");
            File.ReadAllText(readmePath).Trim().Should().NotBeEmpty();
        }
    }

    [Fact]
    public void AddBillingModulesRegistersPricingEngineAndMapsEndpointsCleanly()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddBillingModules();

        using var app = builder.Build();
        app.MapBillingModules();

        var engine = app.Services.GetService<IPricingEngine>();
        engine.Should().BeOfType<PricingEngine>();
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Billing.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root containing Billing.sln.");
    }
}
