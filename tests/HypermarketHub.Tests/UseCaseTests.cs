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
        public Task<IReadOnlyList<PricedItem>?> Reserve(Order order, CancellationToken ct)
        {
            if (Fail)
                throw new HttpRequestException();
            return Task.FromResult<IReadOnlyList<PricedItem>?>(Unavailable ? null : order.Lines.Select(x => new PricedItem(x.ProductId, "Milk", 55, x.Quantity)).ToList());
        }
        public Task Release(Guid id, CancellationToken ct)
        {
            Releases++;
            return Task.CompletedTask;
        }
        public Task FinalizeReservation(Guid id, CancellationToken ct) => Task.CompletedTask;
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
}

