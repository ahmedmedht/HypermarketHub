using BuildingBlocks.Core;
using BuildingBlocks.Validation;
using Inventory.Application;
using Inventory.Domain;
using Xunit;

namespace HypermarketHub.Tests;

[Trait("Category", "Unit")]
public sealed class InventoryUseCaseTests
{
    [Fact]
    public async Task Create_valid_product_persists_normalized_values()
    {
        var store = new Store();
        var result = await new InventoryService(store).Create(new(" 123 ", " Milk ", " Dairy ", 25.50m), default);
        Assert.Equal("123", result.Barcode);
        Assert.Equal("Milk", result.Name);
        Assert.Equal(25.50m, result.Price);
        Assert.True(result.Active);
        Assert.Equal(0, result.Stock);
        Assert.Single(store.Products);
        Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task Invalid_create_does_not_touch_persistence()
    {
        var store = new Store();
        await Assert.ThrowsAsync<InputValidationException>(() => new InventoryService(store).Create(new("", "", "", 0), default));
        Assert.Empty(store.Products);
        Assert.Equal(0, store.Saves);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(10001, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task Invalid_paging_never_reaches_store(int page, int size)
    {
        var store = new Store();
        await Assert.ThrowsAsync<RuleException>(() => new InventoryService(store).List(null, page, size, default));
        Assert.Equal(0, store.Reads);
    }

    [Fact]
    public async Task Query_and_movement_requests_are_forwarded()
    {
        var store = new Store();
        var product = store.Seed(2);
        var service = new InventoryService(store);
        Assert.Single(await service.List("Milk", 1, 20, default));
        Assert.Equal(product.Id, (await service.Get(product.Id, default)).Id);
        Assert.Empty(await service.Movements(product.Id, 1, default));
        Assert.Equal(2, store.Reads);
        await Assert.ThrowsAsync<RuleException>(() => service.List(new string('x', 121), 1, 20, default));
        await Assert.ThrowsAsync<RuleException>(() => service.Movements(product.Id, 0, default));
    }

    [Fact]
    public async Task Missing_product_is_not_found()
    {
        var error = await Assert.ThrowsAsync<RuleException>(() => new InventoryService(new Store()).Get(Guid.NewGuid(), default));
        Assert.Equal(404, error.Status);
    }

    [Fact]
    public async Task Edit_changes_catalog_details_but_not_barcode_or_stock()
    {
        var store = new Store();
        var product = store.Seed(5);
        var result = await new InventoryService(store).Edit(product.Id, new("Updated", "Other", 40, false, Version(product)), default);
        Assert.Equal("Updated", result.Name);
        Assert.Equal("Other", result.Category);
        Assert.Equal(40, result.Price);
        Assert.False(result.Active);
        Assert.Equal(5, result.Stock);
        Assert.Equal(product.Barcode, result.Barcode);
        Assert.Equal(1, store.Saves);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stale_edit_or_adjust_has_no_saved_effect(bool adjust)
    {
        var store = new Store();
        var product = store.Seed(5);
        var service = new InventoryService(store);
        var stale = Convert.ToBase64String(new byte[8]);
        var error = await Assert.ThrowsAsync<RuleException>(async () =>
        {
            if (adjust)
                await service.Adjust(product.Id, new(1, "Receipt", stale), Guid.NewGuid(), default);
            else
                await service.Edit(product.Id, new("Changed", "Other", 1, true, stale), default);
        });
        Assert.Equal(409, error.Status);
        Assert.Equal(0, store.Saves);
        Assert.Equal(5, product.Stock);
        Assert.Equal("Milk", product.Name);
        Assert.False(store.Transaction.Committed);
    }

    [Theory]
    [InlineData(3, 8)]
    [InlineData(-2, 3)]
    public async Task Stock_adjustment_records_actor_and_commits(int delta, int expected)
    {
        var store = new Store();
        var product = store.Seed(5);
        var actor = Guid.NewGuid();
        await new InventoryService(store).Adjust(product.Id, new(delta, " Receipt ", Version(product)), actor, default);
        var movement = Assert.Single(store.MovementsList);
        Assert.Equal(expected, product.Stock);
        Assert.Equal(delta, movement.Delta);
        Assert.Equal(actor, movement.ActorId);
        Assert.Equal("Receipt", movement.Reason);
        Assert.True(store.Transaction.Committed);
        Assert.True(store.Transaction.Disposed);
    }

    [Fact]
    public async Task Receipt_checks_capacity_including_unreleased_stock()
    {
        var store = new Store { OutstandingQuantity = 10 };
        var product = store.Seed(9_999_990);
        await Assert.ThrowsAsync<RuleException>(() => new InventoryService(store).Adjust(product.Id, new(1, "Receipt", Version(product)), Guid.NewGuid(), default));
        Assert.Equal(0, store.Saves);
        Assert.False(store.Transaction.Committed);
        Assert.True(store.Transaction.Disposed);
    }

    [Fact]
    public async Task Reservation_replay_is_independent_of_cart_order()
    {
        var store = new Store();
        var first = store.Seed(5);
        var second = store.Seed(7);
        var id = Guid.NewGuid();
        var service = new InventoryService(store);
        var reservation = await service.Reserve(id, new([new(first.Id, 2), new(second.Id, 3)]), default);
        var replay = await service.Reserve(id, new([new(second.Id, 3), new(first.Id, 2)]), default);
        Assert.Same(reservation, replay);
        Assert.Equal(3, first.Stock);
        Assert.Equal(4, second.Stock);
        Assert.Equal(2, store.MovementsList.Count);
        Assert.Equal(1, store.Saves);
        Assert.All(reservation.Lines, line => Assert.Equal(25.50m, line.UnitPrice));
    }

    [Fact]
    public async Task Reused_reservation_with_different_quantity_is_conflict()
    {
        var store = new Store();
        var p = store.Seed(5);
        var service = new InventoryService(store);
        var id = Guid.NewGuid();
        await service.Reserve(id, new([new(p.Id, 1)]), default);
        var error = await Assert.ThrowsAsync<RuleException>(() => service.Reserve(id, new([new(p.Id, 2)]), default));
        Assert.Equal(409, error.Status);
        Assert.Equal(4, p.Stock);
        Assert.Equal(1, store.Saves);
    }

    [Fact]
    public async Task Missing_product_reservation_does_not_commit()
    {
        var store = new Store();
        var error = await Assert.ThrowsAsync<RuleException>(() => new InventoryService(store).Reserve(Guid.NewGuid(), new([new(Guid.NewGuid(), 1)]), default));
        Assert.Equal(409, error.Status);
        Assert.Empty(store.Reservations);
        Assert.False(store.Transaction.Committed);
        Assert.True(store.Transaction.Disposed);
    }

    [Fact]
    public async Task Release_restores_once_and_writes_compensation_ledger()
    {
        var store = new Store();
        var p = store.Seed(5);
        var service = new InventoryService(store);
        var id = Guid.NewGuid();
        await service.Reserve(id, new([new(p.Id, 2)]), default);
        await service.Release(id, default);
        await service.Release(id, default);
        Assert.Equal(5, p.Stock);
        Assert.True(store.Reservations[id].Released);
        Assert.Equal(2, store.Saves);
        Assert.Equal(new[] { -2, 2 }, store.MovementsList.Select(x => x.Delta));
    }

    [Fact]
    public async Task Unknown_release_creates_tombstone_and_fences_late_reserve()
    {
        var store = new Store();
        var p = store.Seed(5);
        var service = new InventoryService(store);
        var id = Guid.NewGuid();
        await service.Release(id, default);
        Assert.True(store.Reservations[id].Released);
        Assert.Empty(store.MovementsList);
        await Assert.ThrowsAsync<RuleException>(() => service.Reserve(id, new([new(p.Id, 1)]), default));
        Assert.Equal(5, p.Stock);
    }

    [Fact]
    public async Task Finalization_is_repeatable_and_prevents_release()
    {
        var store = new Store();
        var p = store.Seed(5);
        var service = new InventoryService(store);
        var id = Guid.NewGuid();
        await service.Reserve(id, new([new(p.Id, 2)]), default);
        await service.FinalizeReservation(id, default);
        await service.FinalizeReservation(id, default);
        await Assert.ThrowsAsync<RuleException>(() => service.Release(id, default));
        Assert.True(store.Reservations[id].Finalized);
        Assert.Equal(3, p.Stock);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_or_released_reservation_cannot_finalize(bool released)
    {
        var store = new Store();
        var service = new InventoryService(store);
        var id = Guid.NewGuid();
        if (released)
            await service.Release(id, default);
        await Assert.ThrowsAsync<RuleException>(() => service.FinalizeReservation(id, default));
        Assert.False(store.Reservations.GetValueOrDefault(id)?.Finalized ?? false);
    }

    [Fact]
    public async Task Save_failure_does_not_commit_transaction()
    {
        var store = new Store { FailSave = true };
        var p = store.Seed(5);
        await Assert.ThrowsAsync<IOException>(() => new InventoryService(store).Reserve(Guid.NewGuid(), new([new(p.Id, 1)]), default));
        Assert.False(store.Transaction.Committed);
        Assert.True(store.Transaction.Disposed);
        // SQL integration tests, not this in-memory spy, verify rollback of rows.
    }

    private static string Version(Product product) => Convert.ToBase64String(product.Version);

    private sealed class Store : IInventoryStore
    {
        public Dictionary<Guid, Product> Products { get; } = [];
        public Dictionary<Guid, Reservation> Reservations { get; } = [];
        public List<StockMovement> MovementsList { get; } = [];
        public TransactionSpy Transaction { get; private set; } = new();
        public int Saves { get; private set; }
        public int Reads { get; private set; }
        public long OutstandingQuantity { get; init; }
        public bool FailSave { get; init; }
        public Product Seed(int stock)
        {
            var p = Product.Create(Guid.NewGuid().ToString("N"), "Milk", "Dairy", 25.50m);
            if (stock != 0)
                p.Adjust(stock);
            // Simulate SQL's generated rowversion, not a public domain operation.
            typeof(Product).GetProperty(nameof(Product.Version))!.SetValue(p, BitConverter.GetBytes(1L));
            Products.Add(p.Id, p);
            return p;
        }
        public Task<IInventoryTransaction> BeginSerializable(CancellationToken ct) { Transaction = new(); return Task.FromResult<IInventoryTransaction>(Transaction); }
        public Task<Product?> Find(Guid id, CancellationToken ct) => Task.FromResult(Products.GetValueOrDefault(id));
        public Task<Reservation?> FindReservation(Guid id, CancellationToken ct) => Task.FromResult(Reservations.GetValueOrDefault(id));
        public Task<long> CancellableQuantity(Guid id, CancellationToken ct) => Task.FromResult(OutstandingQuantity);
        public Task<IReadOnlyList<ProductView>> List(string? search, int page, int size, CancellationToken ct) { Reads++; return Task.FromResult<IReadOnlyList<ProductView>>(Products.Values.Select(ProductView.From).ToList()); }
        public Task<IReadOnlyList<StockMovement>> Movements(Guid id, int page, CancellationToken ct) { Reads++; return Task.FromResult<IReadOnlyList<StockMovement>>(MovementsList); }
        public void Add(Product p) => Products.Add(p.Id, p);
        public void Add(Reservation r) => Reservations.Add(r.Id, r);
        public void Add(StockMovement m) => MovementsList.Add(m);
        public Task Save(CancellationToken ct) { if (FailSave) throw new IOException("Injected persistence failure."); Saves++; return Task.CompletedTask; }
    }

    private sealed class TransactionSpy : IInventoryTransaction
    {
        public bool Committed { get; private set; }
        public bool Disposed { get; private set; }
        public Task Commit(CancellationToken ct) { Committed = true; return Task.CompletedTask; }
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }
}
