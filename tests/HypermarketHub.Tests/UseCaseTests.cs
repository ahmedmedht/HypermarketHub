using BuildingBlocks.Core;
using Sales.Application;
using Sales.Domain;
using Xunit;
namespace HypermarketHub.Tests;

[Trait("Category", "Component")]
public sealed class UseCaseTests
{
    private sealed class Store : IOrderStore
    {
        public Order? Value { get; set; }
        public int Saves { get; private set; }
        public Task<Order?> Find(Guid id, CancellationToken ct) => Task.FromResult(Value?.Id == id ? Value : null);
        public Task<Order> AddOrGet(Order order, CancellationToken ct)
        {
            Value ??= order;
            return Task.FromResult(Value);
        }
        public Task<IReadOnlyList<OrderView>> List(Guid? customer, int page, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> Pending(CancellationToken ct) => throw new NotSupportedException();
        public Task Save(CancellationToken ct)
        {
            Saves++;
            return Task.CompletedTask;
        }
    }
    private sealed class Inventory : IInventoryClient
    {
        public bool Unavailable { get; set; }
        public bool Fail { get; set; }
        public int Releases { get; private set; }
        public int Finalizations { get; private set; }
        public bool FailRelease { get; init; }
        public bool FailFinalize { get; init; }
        public Task<IReadOnlyList<PricedItem>?> Reserve(Order order, CancellationToken ct)
        {
            if (Fail)
                throw new HttpRequestException();
            return Task.FromResult<IReadOnlyList<PricedItem>?>(Unavailable ? null : order.Lines.Select(x => new PricedItem(x.ProductId, "Milk", 55, x.Quantity)).ToList());
        }
        public Task Release(Guid id, CancellationToken ct)
        {
            if (FailRelease)
                throw new HttpRequestException();
            Releases++;
            return Task.CompletedTask;
        }
        public Task FinalizeReservation(Guid id, CancellationToken ct)
        {
            if (FailFinalize)
                throw new HttpRequestException();
            Finalizations++;
            return Task.CompletedTask;
        }
    }
    private static Order Make() => Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", 200, [new OrderLine { ProductId = Guid.NewGuid(), Quantity = 1 }]);
    [Fact]
    public async Task Cross_customer_access_returns_not_found()
    {
        var store = new Store { Value = Make() };
        var e = await Assert.ThrowsAsync<RuleException>(() => new OrderService(store).Accessible(store.Value.Id, Guid.NewGuid(), false, default));
        Assert.Equal(404, e.Status);
    }
    [Fact]
    public async Task Transient_inventory_failure_keeps_order_pending()
    {
        var store = new Store { Value = Make() };
        await Assert.ThrowsAsync<HttpRequestException>(() => new OrderCoordinator(store, new Inventory { Fail = true }).Process(store.Value.Id, default));
        Assert.Equal(OrderStatus.Pending, store.Value.Status);
        Assert.Equal(0, store.Saves);
    }
    [Fact]
    public async Task Out_of_stock_rejects_order()
    {
        var store = new Store { Value = Make() };
        await new OrderCoordinator(store, new Inventory { Unavailable = true }).Process(store.Value.Id, default);
        Assert.Equal(OrderStatus.Rejected, store.Value.Status);
    }
    [Fact]
    public async Task Cancellation_is_released_before_final_status()
    {
        var store = new Store { Value = Make() };
        store.Value.Cancel();
        var inventory = new Inventory();
        await new OrderCoordinator(store, inventory).Process(store.Value.Id, default);
        Assert.Equal(1, inventory.Releases);
        Assert.Equal(OrderStatus.Cancelled, store.Value.Status);
    }
    [Fact]
    public async Task Reused_idempotency_key_rejects_different_payload()
    {
        var store = new Store();
        var service = new OrderService(store);
        var user = Guid.NewGuid();
        var key = Guid.NewGuid();
        var product = Guid.NewGuid();
        await service.Checkout(user, key, new([new(product, 1)], 100), default);
        var error = await Assert.ThrowsAsync<RuleException>(() => service.Checkout(user, key, new([new(product, 2)], 100), default));
        Assert.Equal(409, error.Status);
    }

    [Fact]
    public async Task Equivalent_checkout_order_and_decimal_scale_return_same_order()
    {
        var store = new Store();
        var service = new OrderService(store);
        var customer = Guid.NewGuid();
        var key = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var first = await service.Checkout(customer, key, new([new(a, 1), new(b, 2)], 100m), default);
        var second = await service.Checkout(customer, key, new([new(b, 2), new(a, 1)], 100.00m), default);
        Assert.Equal(first.Id, second.Id);
    }

    [Fact]
    public async Task Owner_of_order_and_employee_can_access_it()
    {
        var store = new Store { Value = Make() };
        var service = new OrderService(store);
        Assert.Same(store.Value, await service.Accessible(store.Value.Id, store.Value.CustomerId, false, default));
        Assert.Same(store.Value, await service.Accessible(store.Value.Id, Guid.NewGuid(), true, default));
        await Assert.ThrowsAsync<RuleException>(() => service.Accessible(Guid.NewGuid(), store.Value.CustomerId, false, default));
    }

    [Fact]
    public async Task Cancel_and_fulfill_persist_intent_before_remote_effect()
    {
        var store = new Store { Value = Make() };
        var service = new OrderService(store);
        await service.Cancel(store.Value.Id, store.Value.CustomerId, false, default);
        Assert.Equal(OrderStatus.CancellationPending, store.Value.Status);
        Assert.Equal(1, store.Saves);
        store.Value = OrderStateTests.InState(OrderStatus.Confirmed);
        await service.Fulfill(store.Value.Id, default);
        Assert.Equal(OrderStatus.FulfillmentPending, store.Value.Status);
        Assert.Equal(2, store.Saves);
        await Assert.ThrowsAsync<RuleException>(() => service.Fulfill(Guid.NewGuid(), default));
    }

    [Theory]
    [InlineData(OrderStatus.Confirmed)]
    [InlineData(OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Rejected)]
    [InlineData(OrderStatus.Fulfilled)]
    public async Task Coordinator_ignores_completed_work(OrderStatus state)
    {
        var store = new Store { Value = OrderStateTests.InState(state) };
        var inventory = new Inventory { Fail = true, FailRelease = true, FailFinalize = true };
        await new OrderCoordinator(store, inventory).Process(store.Value.Id, default);
        Assert.Equal(0, store.Saves);
        Assert.Equal(state, store.Value.Status);
    }

    [Fact]
    public async Task Coordinator_ignores_missing_order()
    {
        var store = new Store();
        await new OrderCoordinator(store, new Inventory { Fail = true }).Process(Guid.NewGuid(), default);
        Assert.Equal(0, store.Saves);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_remote_completion_keeps_pending_intent(bool fulfillment)
    {
        var state = fulfillment ? OrderStatus.FulfillmentPending : OrderStatus.CancellationPending;
        var store = new Store { Value = OrderStateTests.InState(state) };
        var inventory = new Inventory { FailRelease = !fulfillment, FailFinalize = fulfillment };
        await Assert.ThrowsAsync<HttpRequestException>(() => new OrderCoordinator(store, inventory).Process(store.Value.Id, default));
        Assert.Equal(state, store.Value.Status);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Coordinator_finalizes_before_recording_fulfilled()
    {
        var store = new Store { Value = OrderStateTests.InState(OrderStatus.FulfillmentPending) };
        var inventory = new Inventory();
        await new OrderCoordinator(store, inventory).Process(store.Value.Id, default);
        Assert.Equal(1, inventory.Finalizations);
        Assert.Equal(OrderStatus.Fulfilled, store.Value.Status);
        Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task Price_ceiling_uses_two_durable_steps_before_rejection()
    {
        var order = Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", 1, [new OrderLine { ProductId = Guid.NewGuid(), Quantity = 1 }]);
        var store = new Store { Value = order };
        var inventory = new Inventory();
        var coordinator = new OrderCoordinator(store, inventory);
        await coordinator.Process(order.Id, default);
        Assert.Equal(OrderStatus.CancellationPending, order.Status);
        Assert.Equal(0, inventory.Releases);
        await coordinator.Process(order.Id, default);
        Assert.Equal(OrderStatus.Rejected, order.Status);
        Assert.Equal(1, inventory.Releases);
        Assert.Equal(2, store.Saves);
    }
}
