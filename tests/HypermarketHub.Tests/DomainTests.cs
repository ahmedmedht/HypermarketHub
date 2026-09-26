using BuildingBlocks.Core;
using Identity.Application;
using Inventory.Domain;
using Sales.Domain;
using Xunit;

namespace HypermarketHub.Tests;

[Trait("Category", "Unit")]
public sealed class DomainTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(1.001)]
    [InlineData(1000001)]
    public void Product_rejects_invalid_prices(decimal price) => Assert.Throws<RuleException>(() => Product.Create("123", "Milk", "Dairy", price));

    [Fact]
    public void Reserving_more_than_available_preserves_stock()
    {
        var p = Product.Create("123", "Milk", "Dairy", 55);
        p.Adjust(5);
        Assert.Throws<RuleException>(() => p.Reserve(6));
        Assert.Equal(5, p.Stock);
    }
    [Fact]
    public void Inactive_product_cannot_be_reserved()
    {
        var p = Product.Create("123", "Milk", "Dairy", 55);
        p.Adjust(5);
        p.Edit("Milk", "Dairy", 55, false);
        Assert.Throws<RuleException>(() => p.Reserve(1));
    }
    [Fact]
    public void Stock_cannot_be_negative()
    {
        var p = Product.Create("123", "Milk", "Dairy", 55);
        Assert.Throws<RuleException>(() => p.Adjust(-1));
    }
    [Theory]
    [InlineData("short")]
    [InlineData("onlylowercasepassword")]
    [InlineData("NoSymbols123456")]
    public void Weak_passwords_are_rejected(string password) => Assert.Throws<RuleException>(() => Credentials.Password(password));

    private static Order Make(decimal maximum = 200) => Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", maximum, [new OrderLine { ProductId = Guid.NewGuid(), Quantity = 2 }]);
    private static PricedItem[] Price(Order o, decimal price) => [new(o.Lines[0].ProductId, "Milk", price, 2)];
    [Fact]
    public void Prices_come_from_inventory_and_total_uses_decimal()
    {
        var o = Make();
        o.Confirm(Price(o, 55.25m));
        Assert.Equal(110.50m, o.Total);
        Assert.Equal(OrderStatus.Confirmed, o.Status);
    }
    [Fact]
    public void Price_increase_above_customer_limit_requires_compensation()
    {
        var o = Make(100);
        o.Confirm(Price(o, 55));
        Assert.Equal(OrderStatus.CancellationPending, o.Status);
        o.Released();
        Assert.Equal(OrderStatus.Rejected, o.Status);
    }
    [Fact]
    public void Cancellation_is_idempotent_and_requires_inventory_release()
    {
        var o = Make();
        o.Cancel();
        o.Cancel();
        Assert.Equal(OrderStatus.CancellationPending, o.Status);
        o.Released();
        o.Cancel();
        Assert.Equal(OrderStatus.Cancelled, o.Status);
    }
    [Fact]
    public void Fulfilled_order_cannot_be_cancelled()
    {
        var o = Make();
        o.Confirm(Price(o, 10));
        o.Fulfill();
        o.Finalized();
        Assert.Throws<RuleException>(o.Cancel);
    }
    [Fact]
    public void Pending_order_cannot_be_fulfilled() => Assert.Throws<RuleException>(() => Make().Fulfill());
    [Fact]
    public void Duplicate_products_are_rejected()
    {
        var id = Guid.NewGuid();
        Assert.Throws<RuleException>(() => Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", 100,
            [new OrderLine { ProductId = id, Quantity = 1 }, new OrderLine { ProductId = id, Quantity = 1 }]));
    }
    [Fact]
    public void Inventory_response_cannot_change_quantities()
    {
        var o = Make();
        Assert.Throws<RuleException>(() => o.Confirm([new(o.Lines[0].ProductId, "Milk", 10, 99)]));
    }
    [Fact]
    public void Domain_layer_has_no_framework_dependencies()
    {
        foreach (var assembly in new[] { typeof(Product).Assembly, typeof(Order).Assembly, typeof(Identity.Domain.Account).Assembly })
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), r => r.Name!.Contains("EntityFramework") || r.Name.Contains("AspNetCore") || r.Name.EndsWith("Infrastructure"));
    }
}

