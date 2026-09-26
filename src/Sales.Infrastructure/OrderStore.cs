using BuildingBlocks.Core;
using Sales.Application;
using Sales.Domain;
using Microsoft.EntityFrameworkCore;
namespace Sales.Infrastructure;

public sealed class OrderStore(SalesDb db) : IOrderStore
{
    public Task<Order?> Find(Guid id, CancellationToken ct) => db.Orders.Include(x => x.Lines).Include(x => x.Events).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
    public async Task<Order> AddOrGet(Order order, CancellationToken ct)
    {
        var existing = await db.Orders.Include(x => x.Lines).SingleOrDefaultAsync(x => x.CustomerId == order.CustomerId && x.IdempotencyKey == order.IdempotencyKey, ct);
        if (existing is not null)
            return existing;
        db.Orders.Add(order);
        try
        {
            await db.SaveChangesAsync(ct);
            return order;
        }
        catch (DbUpdateException e) when (e.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            db.ChangeTracker.Clear();
            return await db.Orders.Include(x => x.Lines).SingleAsync(x => x.CustomerId == order.CustomerId && x.IdempotencyKey == order.IdempotencyKey, ct);
        }
    }
    public async Task<IReadOnlyList<OrderView>> List(Guid? customer, int page, CancellationToken ct)
    {
        Guard.Against(page is < 1 or > 10000, "Invalid page.");
        var query = db.Orders.AsNoTracking().Include(x => x.Lines).AsQueryable();
        if (customer.HasValue)
            query = query.Where(x => x.CustomerId == customer);
        return (await query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((page - 1) * 50).Take(50).ToListAsync(ct)).Select(OrderView.From).ToList();
    }
    public async Task<IReadOnlyList<Guid>> Pending(CancellationToken ct) => await db.Orders.AsNoTracking()
        .Where(x => (x.Status == OrderStatus.Pending || x.Status == OrderStatus.CancellationPending || x.Status == OrderStatus.FulfillmentPending) && x.NextAttemptAt <= DateTimeOffset.UtcNow)
        .OrderBy(x => x.NextAttemptAt).Take(50).Select(x => x.Id).ToListAsync(ct);
    public async Task Save(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { throw new RuleException(409, "Order changed; reload and retry."); }
    }
}
