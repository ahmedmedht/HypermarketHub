using System.Security.Cryptography;
using BuildingBlocks.Validation;
using System.Text.Json;
using BuildingBlocks.Core;
using Sales.Domain;
namespace Sales.Application;

public sealed record CartItem(Guid ProductId, int Quantity);
public sealed record CheckoutInput(List<CartItem> Items, decimal MaximumTotal);
public sealed record OrderView(Guid Id, Guid CustomerId, string Status, decimal Total, string Currency, string? FailureReason, DateTimeOffset CreatedAt, IReadOnlyList<PricedItem> Items)
{
    public static OrderView From(Order order) => new(order.Id, order.CustomerId, order.Status.ToString(), order.Total, order.Currency, order.FailureReason, order.CreatedAt,
        order.Lines.Select(x => new PricedItem(x.ProductId, x.ProductName, x.UnitPrice, x.Quantity)).ToList());
}
public interface IOrderStore
{
    Task<Order?> Find(Guid id, CancellationToken ct);
    Task<Order> AddOrGet(Order order, CancellationToken ct);
    Task<IReadOnlyList<OrderView>> List(Guid? customer, int page, CancellationToken ct);
    Task<IReadOnlyList<Guid>> Pending(CancellationToken ct);
    Task Save(CancellationToken ct);
}
public interface IInventoryClient
{
    Task<IReadOnlyList<PricedItem>?> Reserve(Order order, CancellationToken ct);
    Task Release(Guid id, CancellationToken ct);
    Task FinalizeReservation(Guid id, CancellationToken ct);
}

public sealed class OrderService(IOrderStore store)
{
    public async Task<OrderView> Checkout(Guid customer, Guid key, CheckoutInput input, CancellationToken ct)
    {
        InputValidation.Ensure(new CheckoutInputValidator(), input);
        var sorted = input.Items!.OrderBy(x => x.ProductId).ToList();
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Items = sorted,
            MaximumTotal = input.MaximumTotal.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
        })));
        var order = Order.Create(customer, key, hash, input.MaximumTotal, sorted.Select(x => new OrderLine { ProductId = x.ProductId, Quantity = x.Quantity }).ToList());
        var saved = await store.AddOrGet(order, ct);
        Guard.Against(saved.RequestHash != hash, "Idempotency key was already used with a different request.", 409);
        return OrderView.From(saved);
    }
    public async Task<Order> Accessible(Guid id, Guid user, bool employee, CancellationToken ct)
    {
        var order = await store.Find(id, ct);
        // Return 404 for another customer's object to avoid exposing its existence.
        Guard.Against(order is null || (!employee && order.CustomerId != user), "Order not found.", 404);
        return order!;
    }
    public async Task Cancel(Guid id, Guid user, bool employee, CancellationToken ct)
    {
        var order = await Accessible(id, user, employee, ct);
        order.Cancel();
        await store.Save(ct);
    }
    public async Task Fulfill(Guid id, CancellationToken ct)
    {
        var order = await store.Find(id, ct) ?? throw new RuleException(404, "Order not found.");
        order.Fulfill();
        await store.Save(ct);
    }
}

public sealed class OrderCoordinator(IOrderStore store, IInventoryClient inventory)
{
    public async Task Process(Guid id, CancellationToken ct)
    {
        var order = await store.Find(id, ct);
        if (order is null || order.Status is not (OrderStatus.Pending or OrderStatus.CancellationPending or OrderStatus.FulfillmentPending))
            return;
        if (order.Status == OrderStatus.FulfillmentPending)
        {
            await inventory.FinalizeReservation(id, ct);
            order.Finalized();
        }
        else if (order.Status == OrderStatus.CancellationPending)
        {
            await inventory.Release(id, ct);
            order.Released();
        }
        else
        {
            var items = await inventory.Reserve(order, ct);
            if (items is null)
                order.Reject();
            else
                order.Confirm(items);
        }
        await store.Save(ct);
    }
}
