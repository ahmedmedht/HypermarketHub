using BuildingBlocks.Core;
using Sales.Domain;
using Xunit;

namespace HypermarketHub.Tests;

[Trait("Category", "Unit")]
public sealed class OrderStateTests
{
    public static IEnumerable<object[]> States => Enum.GetValues<OrderStatus>().Select(s => new object[] { s });
    public static Order InState(OrderStatus status)
    {
        var order = Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", 100, [new OrderLine { ProductId = Guid.NewGuid(), Quantity = 1 }]);
        switch (status)
        {
            case OrderStatus.Confirmed:
                Confirm(order);
                break;
            case OrderStatus.FulfillmentPending:
                Confirm(order);
                order.Fulfill();
                break;
            case OrderStatus.Fulfilled:
                Confirm(order);
                order.Fulfill();
                order.Finalized();
                break;
            case OrderStatus.CancellationPending:
                order.Cancel();
                break;
            case OrderStatus.Cancelled:
                order.Cancel();
                order.Released();
                break;
            case OrderStatus.Rejected:
                order.Reject();
                break;
        }
        return order;
    }
    private static void Confirm(Order o) => o.Confirm([new(o.Lines[0].ProductId, "Milk", 10, 1)]);

    [Theory, MemberData(nameof(States))]
    public void Cancellation_obeys_the_state_matrix(OrderStatus status)
    {
        var o = InState(status);
        if (status is OrderStatus.Fulfilled or OrderStatus.FulfillmentPending)
        { Assert.Equal(409, Assert.Throws<RuleException>(o.Cancel).Status); Assert.Equal(status, o.Status); }
        else
        {
            o.Cancel();
            Assert.Equal(status is OrderStatus.Cancelled or OrderStatus.Rejected ? status : OrderStatus.CancellationPending, o.Status);
        }
    }

    [Theory, MemberData(nameof(States))]
    public void Fulfillment_obeys_the_state_matrix(OrderStatus status)
    {
        var o = InState(status);
        if (status is OrderStatus.Confirmed or OrderStatus.FulfillmentPending or OrderStatus.Fulfilled)
        { o.Fulfill(); Assert.Equal(status == OrderStatus.Fulfilled ? OrderStatus.Fulfilled : OrderStatus.FulfillmentPending, o.Status); }
        else
        { Assert.Equal(409, Assert.Throws<RuleException>(o.Fulfill).Status); Assert.Equal(status, o.Status); }
    }

    [Theory, MemberData(nameof(States))]
    public void Only_pending_orders_can_be_confirmed_or_rejected(OrderStatus status)
    {
        var o = InState(status);
        if (status == OrderStatus.Pending)
        { Confirm(o); Assert.Equal(OrderStatus.Confirmed, o.Status); }
        else
        { Assert.Throws<RuleException>(() => Confirm(o)); Assert.Throws<RuleException>(o.Reject); Assert.Equal(status, o.Status); }
    }

    [Theory, MemberData(nameof(States))]
    public void Final_callbacks_require_their_matching_pending_state(OrderStatus status)
    {
        var o = InState(status);
        if (status == OrderStatus.FulfillmentPending)
        { o.Finalized(); Assert.Equal(OrderStatus.Fulfilled, o.Status); }
        else
            Assert.Throws<RuleException>(o.Finalized);
        o = InState(status);
        if (status == OrderStatus.CancellationPending)
        { o.Released(); Assert.Equal(OrderStatus.Cancelled, o.Status); }
        else
            Assert.Throws<RuleException>(o.Released);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("quantity")]
    [InlineData("negative")]
    [InlineData("precision")]
    [InlineData("too-large")]
    [InlineData("name")]
    [InlineData("null-item")]
    public void Invalid_dependency_response_does_not_partially_mutate_order(string defect)
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var o = Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", 100, [new() { ProductId = a, Quantity = 1 }, new() { ProductId = b, Quantity = 1 }]);
        List<PricedItem> prices = [new(a, "Valid first line", 10, 1), new(b, "Milk", 10, 1)];
        prices[1] = defect switch
        {
            "missing" => prices[1] with { ProductId = Guid.NewGuid() },
            "duplicate" => prices[1] with { ProductId = a },
            "quantity" => prices[1] with { Quantity = 2 },
            "negative" => prices[1] with { UnitPrice = -1 },
            "precision" => prices[1] with { UnitPrice = .001m },
            "too-large" => prices[1] with { UnitPrice = 1_000_001m },
            "name" => prices[1] with { ProductName = "" },
            _ => null!
        };
        Assert.Equal(502, Assert.Throws<RuleException>(() => o.Confirm(prices)).Status);
        Assert.Equal(OrderStatus.Pending, o.Status);
        Assert.Equal(0, o.Total);
        Assert.All(o.Lines, line => { Assert.Equal(0, line.UnitPrice); Assert.Equal("", line.ProductName); });
        Assert.Single(o.Events);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Invalid_jitter_is_rejected_without_mutation(double jitter)
    {
        var o = InState(OrderStatus.Pending);
        var before = o.NextAttemptAt;
        Assert.Throws<RuleException>(() => o.RetryLater(DateTimeOffset.UnixEpoch, jitter));
        Assert.Equal(0, o.Attempts);
        Assert.Equal(before, o.NextAttemptAt);
    }

    [Theory]
    [InlineData(1, 0, 2)]
    [InlineData(1, .5, 3)]
    [InlineData(5, 0, 30)]
    [InlineData(100, .5, 45)]
    public void Retry_delay_has_documented_boundaries(int attempt, double jitter, double seconds)
        => Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(seconds), RetrySchedule.Next(attempt, DateTimeOffset.UnixEpoch, jitter));
}
