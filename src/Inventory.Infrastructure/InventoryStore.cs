using System.Data;
using BuildingBlocks.Core;
using Inventory.Application;
using Inventory.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
namespace Inventory.Infrastructure;

public sealed class InventoryStore(InventoryDb db) : IInventoryStore
{
    public async Task<IInventoryTransaction> BeginSerializable(CancellationToken ct) => new Transaction(await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct));
    public Task<Product?> Find(Guid id, CancellationToken ct) => db.Products.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<Reservation?> FindReservation(Guid id, CancellationToken ct) => db.Reservations.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<long> CancellableQuantity(Guid productId, CancellationToken ct) => db.Reservations.Where(x => !x.Released && !x.Finalized)
        .SelectMany(x => x.Lines).Where(x => x.ProductId == productId).SumAsync(x => (long)x.Quantity, ct);
    public async Task<IReadOnlyList<ProductView>> List(string? search, int page, int size, CancellationToken ct)
    {
        var query = db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(x => x.Name.Contains(search) || x.Barcode == search);
        return (await query.OrderBy(x => x.Name).ThenBy(x => x.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct)).Select(ProductView.From).ToList();
    }
    public async Task<IReadOnlyList<StockMovement>> Movements(Guid id, int page, CancellationToken ct) => await db.StockMovements.AsNoTracking()
        .Where(x => x.ProductId == id).OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((page - 1) * 50).Take(50).ToListAsync(ct);
    public void Add(Product product) => db.Products.Add(product);
    public void Add(Reservation reservation) => db.Reservations.Add(reservation);
    public void Add(StockMovement movement) => db.StockMovements.Add(movement);
    public async Task Save(CancellationToken ct)
    {
        try
        { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new RuleException(409, "Product changed; reload and retry."); }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        { throw new RuleException(409, "A unique inventory identifier already exists."); }
    }
    private sealed class Transaction(IDbContextTransaction transaction) : IInventoryTransaction
    {
        public Task Commit(CancellationToken ct) => transaction.CommitAsync(ct);
        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
