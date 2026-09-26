using System.Security.Cryptography;
using System.Text;
using BuildingBlocks.Core;
using BuildingBlocks.Validation;
using Inventory.Domain;
namespace Inventory.Application;

public sealed record ProductInput(string Barcode, string Name, string Category, decimal Price);
public sealed record ProductEdit(string Name, string Category, decimal Price, bool Active, string Version);
public sealed record StockInput(int Delta, string Reason, string Version);
public sealed record ReserveItem(Guid ProductId, int Quantity);
public sealed record ReserveRequest(List<ReserveItem> Items);
public sealed record ProductView(Guid Id, string Barcode, string Name, string Category, decimal Price, int Stock, bool Active, string Version)
{
    public static ProductView From(Product p) => new(p.Id, p.Barcode, p.Name, p.Category, p.Price, p.Stock, p.Active, Convert.ToBase64String(p.Version));
}
public interface IInventoryTransaction : IAsyncDisposable { Task Commit(CancellationToken ct); }
public interface IInventoryStore
{
    Task<IInventoryTransaction> BeginSerializable(CancellationToken ct);
    Task<Product?> Find(Guid id, CancellationToken ct);
    Task<Reservation?> FindReservation(Guid id, CancellationToken ct);
    Task<long> CancellableQuantity(Guid productId, CancellationToken ct);
    Task<IReadOnlyList<ProductView>> List(string? search, int page, int size, CancellationToken ct);
    Task<IReadOnlyList<StockMovement>> Movements(Guid id, int page, CancellationToken ct);
    void Add(Product product);
    void Add(Reservation reservation);
    void Add(StockMovement movement);
    Task Save(CancellationToken ct);
}
public sealed class InventoryService(IInventoryStore store)
{
    public async Task<ProductView> Create(ProductInput input, CancellationToken ct)
    {
        InputValidation.Ensure(new ProductInputValidator(), input);
        var product = Product.Create(input.Barcode, input.Name, input.Category, input.Price);
        store.Add(product);
        await store.Save(ct);
        return ProductView.From(product);
    }
    public Task<IReadOnlyList<ProductView>> List(string? search, int page, int size, CancellationToken ct)
    {
        Guard.Against(page is < 1 or > 10000 || size is < 1 or > 100 || search?.Length > 120, "Invalid pagination or search.");
        return store.List(search, page, size, ct);
    }
    public async Task<ProductView> Get(Guid id, CancellationToken ct) => ProductView.From(await RequiredProduct(id, ct));
    public async Task<ProductView> Edit(Guid id, ProductEdit input, CancellationToken ct)
    {
        InputValidation.Ensure(new ProductEditValidator(), input);
        var product = await RequiredProduct(id, ct);
        CheckVersion(product, input.Version);
        product.Edit(input.Name, input.Category, input.Price, input.Active);
        await store.Save(ct);
        return ProductView.From(product);
    }
    public async Task<ProductView> Adjust(Guid id, StockInput input, Guid actor, CancellationToken ct)
    {
        InputValidation.Ensure(new StockInputValidator(), input);
        await using var transaction = await store.BeginSerializable(ct);
        var product = await RequiredProduct(id, ct);
        CheckVersion(product, input.Version);
        var cancellable = input.Delta > 0 ? await store.CancellableQuantity(id, ct) : 0;
        Guard.Against((long)product.Stock + input.Delta + cancellable > 10_000_000, "Receipt would exceed capacity including reserved items.", 409);
        product.Adjust(input.Delta);
        store.Add(new StockMovement { ProductId = id, Delta = input.Delta, Reason = input.Reason.Trim(), ActorId = actor });
        await store.Save(ct);
        await transaction.Commit(ct);
        return ProductView.From(product);
    }
    public Task<IReadOnlyList<StockMovement>> Movements(Guid id, int page, CancellationToken ct)
    {
        Guard.Against(page is < 1 or > 10000, "Invalid page.");
        return store.Movements(id, page, ct);
    }
    public async Task<Reservation> Reserve(Guid id, ReserveRequest request, CancellationToken ct)
    {
        InputValidation.Ensure(new ReserveRequestValidator(), request);
        Guard.Against(id == Guid.Empty, "A reservation ID is required.");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(";", request.Items.OrderBy(x => x.ProductId)
            .Select(x => FormattableString.Invariant($"{x.ProductId}:{x.Quantity}"))))));
        await using var transaction = await store.BeginSerializable(ct);
        var existing = await store.FindReservation(id, ct);
        if (existing is not null)
        {
            Guard.Against(existing.Released, "Reservation already cancelled.", 409);
            Guard.Against(existing.RequestHash != hash, "Reservation payload does not match.", 409);
            return existing;
        }
        var reservation = new Reservation { Id = id, RequestHash = hash };
        foreach (var item in request.Items.OrderBy(x => x.ProductId))
        {
            var product = await store.Find(item.ProductId, ct) ?? throw new RuleException(409, "A product is unavailable.");
            product.Reserve(item.Quantity);
            reservation.Lines.Add(new ReservationLine { ProductId = product.Id, ProductName = product.Name, UnitPrice = product.Price, Quantity = item.Quantity });
            store.Add(new StockMovement { ProductId = product.Id, Delta = -item.Quantity, Reason = $"Order reservation {id}" });
        }
        store.Add(reservation);
        await store.Save(ct);
        await transaction.Commit(ct);
        return reservation;
    }
    public async Task Release(Guid id, CancellationToken ct)
    {
        Guard.Against(id == Guid.Empty, "A reservation ID is required.");
        await using var transaction = await store.BeginSerializable(ct);
        var reservation = await store.FindReservation(id, ct);
        Guard.Against(reservation?.Finalized == true, "A finalized reservation cannot be released.", 409);
        if (reservation?.Released == true)
            return;
        if (reservation is null)
            store.Add(new Reservation { Id = id, Released = true });
        else
        {
            foreach (var line in reservation.Lines.OrderBy(x => x.ProductId))
            {
                var product = await RequiredProduct(line.ProductId, ct);
                product.Adjust(line.Quantity);
                store.Add(new StockMovement { ProductId = product.Id, Delta = line.Quantity, Reason = $"Order cancellation {id}" });
            }
            reservation.Released = true;
        }
        await store.Save(ct);
        await transaction.Commit(ct);
    }
    public async Task FinalizeReservation(Guid id, CancellationToken ct)
    {
        Guard.Against(id == Guid.Empty, "A reservation ID is required.");
        await using var transaction = await store.BeginSerializable(ct);
        var reservation = await store.FindReservation(id, ct);
        Guard.Against(reservation is null || reservation.Released, "Reservation cannot be finalized.", 409);
        reservation!.Finalized = true;
        await store.Save(ct);
        await transaction.Commit(ct);
    }
    private async Task<Product> RequiredProduct(Guid id, CancellationToken ct) => await store.Find(id, ct) ?? throw new RuleException(404, "Product not found.");
    private static void CheckVersion(Product product, string version) => Guard.Against(Convert.ToBase64String(product.Version) != version, "Product changed; reload and retry.", 409);
}
