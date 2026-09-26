using FsCheck.Xunit;
using Inventory.Domain;
using Sales.Domain;
using Xunit;
namespace HypermarketHub.DomainTests;

[Trait("Category", "Property")]
public sealed class PropertyTests
{
    [Property(MaxTest = 300)]
    public bool Stock_reserve_and_compensation_conserve_units(int input)
    {
        var quantity = (int)(Math.Abs((long)input) % 1000) + 1;
        var product = Product.Create("123", "Milk", "Dairy", 55);
        product.Adjust(quantity);
        product.Reserve(quantity);
        product.Adjust(quantity);
        return product.Stock == quantity;
    }
    [Property(MaxTest = 300)]
    public bool Decimal_total_matches_price_times_quantity(int centsInput, int quantityInput)
    {
        var cents = (int)(Math.Abs((long)centsInput) % 100000) + 1;
        var quantity = (int)(Math.Abs((long)quantityInput) % 1000) + 1;
        var id = Guid.NewGuid();
        var order = Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", 50_000_000_000m, [new OrderLine { ProductId = id, Quantity = quantity }]);
        order.Confirm([new(id, "Product", cents / 100m, quantity)]);
        return order.Total == cents / 100m * quantity && order.Status == OrderStatus.Confirmed;
    }
    [Property(MaxTest = 300)]
    public bool Retry_delays_are_positive_and_never_exceed_sixty_seconds(int attemptInput, int jitterInput)
    {
        var attempt = (int)(Math.Abs((long)attemptInput) % 1000) + 1;
        var jitter = Math.Abs((long)jitterInput) % 10000 / 10000d;
        var now = DateTimeOffset.UnixEpoch;
        var seconds = (RetrySchedule.Next(attempt, now, jitter) - now).TotalSeconds;
        return seconds >= 2 && seconds <= 60;
    }
}
