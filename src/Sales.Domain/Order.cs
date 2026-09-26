using BuildingBlocks.Core;
namespace Sales.Domain;

public enum OrderStatus
{
    Pending, Confirmed, CancellationPending, Cancelled, Rejected, FulfillmentPending, Fulfilled
}

public sealed class Order
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid CustomerId { get; private set; }
    public Guid IdempotencyKey { get; private set; }
    public string RequestHash { get; private set; } = "";
    public decimal MaximumTotal { get; private set; }
    public decimal Total { get; private set; }
    public string Currency { get; private set; } = "EGP";
    public OrderStatus Status { get; private set; } = OrderStatus.Pending;
    public string? FailureReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset NextAttemptAt { get; private set; } = DateTimeOffset.UtcNow;
    public int Attempts { get; private set; }
    public byte[] Version { get; private set; } = [];
    public List<OrderLine> Lines { get; private set; } = [];
    public List<OrderEvent> Events { get; private set; } = [];
    private Order()
    {
    }

    public static Order Create(Guid customer, Guid key, string hash, decimal maximumTotal, List<OrderLine> lines)
    {
        Guard.Against(customer == Guid.Empty || key == Guid.Empty, "Customer and idempotency key are required.");
        Guard.Against(maximumTotal <= 0 || maximumTotal > 50_000_000_000m || decimal.Round(maximumTotal, 2) != maximumTotal, "Invalid maximum total.");
        Guard.Against(lines is null || lines.Count is < 1 or > 50 || lines.Any(x => x is null || x.ProductId == Guid.Empty || x.Quantity is < 1 or > 1000), "Invalid cart.");
        Guard.Against(lines!.Select(x => x.ProductId).Distinct().Count() != lines.Count, "Duplicate products are not allowed.");
        var order = new Order { CustomerId = customer, IdempotencyKey = key, RequestHash = hash, MaximumTotal = maximumTotal, Lines = lines };
        order.Record("OrderAccepted");
        return order;
    }
    public void Confirm(IReadOnlyList<PricedItem> priced)
    {
        Guard.Against(Status != OrderStatus.Pending, "Order is not pending.", 409);
        Guard.Against(priced is null || priced.Count != Lines.Count || priced.Any(x => x is null)
            || priced.Select(x => x.ProductId).Distinct().Count() != Lines.Count, "Invalid inventory response.", 502);
        // Validate the complete dependency response before changing any line.
        foreach (var line in Lines)
        {
            var item = priced!.SingleOrDefault(x => x.ProductId == line.ProductId);
            Guard.Against(item is null || item.Quantity != line.Quantity || item.UnitPrice <= 0 || item.UnitPrice > 1_000_000
                || decimal.Round(item.UnitPrice, 2) != item.UnitPrice || string.IsNullOrWhiteSpace(item.ProductName) || item.ProductName.Length > 120,
                "Invalid inventory response.", 502);
        }
        foreach (var line in Lines)
        {
            var item = priced!.Single(x => x.ProductId == line.ProductId);
            line.ProductName = item.ProductName;
            line.UnitPrice = item.UnitPrice;
        }
        Total = Lines.Sum(x => x.Quantity * x.UnitPrice);
        if (Total > MaximumTotal)
        {
            FailureReason = "Price exceeded the accepted maximum total.";
            Status = OrderStatus.CancellationPending;
        }
        else
            Status = OrderStatus.Confirmed;
        Record(Status.ToString());
    }
    public void Cancel()
    {
        if (Status is OrderStatus.Cancelled or OrderStatus.Rejected or OrderStatus.CancellationPending)
            return;
        Guard.Against(Status is OrderStatus.Fulfilled or OrderStatus.FulfillmentPending, "Orders committed to fulfillment require a separate returns process.", 409);
        Status = OrderStatus.CancellationPending;
        NextAttemptAt = DateTimeOffset.UtcNow;
        Record("CancellationRequested");
    }
    public void Released()
    {
        Guard.Against(Status != OrderStatus.CancellationPending, "Cancellation is not pending.", 409);
        Status = FailureReason is null ? OrderStatus.Cancelled : OrderStatus.Rejected;
        Record(Status.ToString());
    }
    public void Reject()
    {
        Guard.Against(Status != OrderStatus.Pending, "Order is not pending.", 409);
        FailureReason = "One or more products are unavailable.";
        Status = OrderStatus.Rejected;
        Record("OrderRejected");
    }
    public void Fulfill()
    {
        if (Status is OrderStatus.FulfillmentPending or OrderStatus.Fulfilled)
            return;
        Guard.Against(Status != OrderStatus.Confirmed, "Only confirmed orders can be fulfilled.", 409);
        Status = OrderStatus.FulfillmentPending;
        NextAttemptAt = DateTimeOffset.UtcNow;
        Record("FulfillmentRequested");
    }
    public void Finalized()
    {
        Guard.Against(Status != OrderStatus.FulfillmentPending, "Fulfillment is not pending.", 409);
        Status = OrderStatus.Fulfilled;
        Record("OrderFulfilled");
    }
    public void RetryLater(DateTimeOffset now, double jitter)
    {
        var attempts = Math.Min(Attempts + 1, 1_000_000);
        var next = RetrySchedule.Next(attempts, now, jitter);
        Attempts = attempts;
        NextAttemptAt = next;
    }
    private void Record(string action) => Events.Add(new OrderEvent { Action = action });
}

public sealed record PricedItem(Guid ProductId, string ProductName, decimal UnitPrice, int Quantity);
public sealed class OrderLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
}
public sealed class OrderEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public string Action { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
