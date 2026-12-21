using System.Reflection;
using HarvestBridge.BLL.Services.Logistics;
using HarvestBridge.DAL.EF;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.IntegrationTests;

// Presentation -> Business Logic -> Data Access. A failure here means a class was put in the wrong tier.
public sealed class ThreeTierArchitectureTests
{
    private static readonly Assembly Presentation = typeof(Program).Assembly;
    private static readonly Assembly BusinessLogic = typeof(LogisticsAccess).Assembly;
    private static readonly Assembly DataAccess = typeof(HarvestBridgeDbContext).Assembly;

    [Fact]
    public void Business_logic_leaves_queries_and_saves_to_repositories()
    {
        // Any DbSet query, SaveChanges call or EF extension in the business tier adds one of these references.
        var references = BusinessLogic.GetReferencedAssemblies().Select(a => a.Name!).ToArray();

        Assert.DoesNotContain(references, name =>
            name.Contains("EntityFrameworkCore", StringComparison.Ordinal) ||
            name.Contains("SqlClient", StringComparison.Ordinal));
    }

    [Fact]
    public void Lower_tiers_do_not_reference_higher_tiers()
    {
        Assert.DoesNotContain(DataAccess.GetReferencedAssemblies(), a =>
            a.Name == BusinessLogic.GetName().Name || a.Name == Presentation.GetName().Name);
        Assert.DoesNotContain(BusinessLogic.GetReferencedAssemblies(), a =>
            a.Name == Presentation.GetName().Name);
    }

    [Fact]
    public void Controllers_call_business_services_only()
    {
        var controllers = Presentation.GetTypes()
            .Where(type => type.IsAssignableTo(typeof(ControllerBase)) && !type.IsAbstract).ToArray();

        Assert.NotEmpty(controllers);
        foreach (var controller in controllers)
        {
            var dataDependencies = controller.GetConstructors().SelectMany(c => c.GetParameters())
                .Concat(controller.GetMethods().SelectMany(m => m.GetParameters())
                    .Where(p => p.GetCustomAttribute<FromServicesAttribute>() is not null))
                .Where(p => p.ParameterType.Assembly == DataAccess)
                .Select(p => $"{controller.Name}: {p.ParameterType.Name}");
            Assert.Empty(dataDependencies);
        }
    }
}
