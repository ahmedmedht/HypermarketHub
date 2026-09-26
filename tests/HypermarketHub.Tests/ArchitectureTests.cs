using Identity.Application;
using Inventory.Application;
using Sales.Application;
using Xunit;
namespace HypermarketHub.Tests;

[Trait("Category", "Architecture")]
public sealed class ArchitectureTests
{
    [Fact]
    public void Application_layers_have_no_database_or_web_dependencies()
    {
        foreach (var assembly in new[] { typeof(IAuthService).Assembly, typeof(InventoryService).Assembly, typeof(OrderService).Assembly })
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), x => x.Name!.Contains("EntityFramework") || x.Name.Contains("AspNetCore") || x.Name.EndsWith("Infrastructure"));
    }
    [Fact]
    public void Service_applications_do_not_reference_other_services()
    {
        foreach (var assembly in new[] { typeof(IAuthService).Assembly, typeof(InventoryService).Assembly, typeof(OrderService).Assembly })
        {
            var service = assembly.GetName().Name!.Split('.')[0];
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), x => new[] { "Identity", "Inventory", "Sales" }.Any(s => s != service && x.Name!.StartsWith(s + ".")));
        }
    }
}
