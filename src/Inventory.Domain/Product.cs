using BuildingBlocks.Core;
namespace Inventory.Domain;

public sealed class Product
{
    private Product()
    {
    }
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Barcode { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Category { get; private set; } = "";
    public decimal Price { get; private set; }
    public int Stock { get; private set; }
    public bool Active { get; private set; } = true;
    public byte[] Version { get; private set; } = [];

    public static Product Create(string barcode, string name, string category, decimal price)
    {
        var product = new Product { Barcode = Guard.Text(barcode, 32, "Barcode") };
        product.Edit(name, category, price, true);
        return product;
    }
    public void Edit(string name, string category, decimal price, bool active)
    {
        Guard.Against(price <= 0 || price > 1_000_000 || decimal.Round(price, 2) != price, "Price must be positive with at most two decimal places.");
        Name = Guard.Text(name, 120, "Name");
        Category = Guard.Text(category, 80, "Category");
        Price = price;
        Active = active;
    }
    public void Adjust(int delta)
    {
        Guard.Against(delta == 0 || (long)Stock + delta < 0 || (long)Stock + delta > 10_000_000, "Stock adjustment exceeds allowed range.", 409);
        Stock += delta;
    }
    public void Reserve(int quantity)
    {
        Guard.Against(quantity < 1 || quantity > 1000, "Quantity must be 1 to 1000.");
        Guard.Against(!Active || Stock < quantity, "A product is unavailable or has insufficient stock.", 409);
        Adjust(-quantity);
    }
}

public sealed class StockMovement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductId { get; set; }
    public int Delta { get; set; }
    public string Reason { get; set; } = "";
    public Guid ActorId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class Reservation
{
    public Guid Id { get; set; }
    public string RequestHash { get; set; } = "";
    public bool Released { get; set; }
    public bool Finalized { get; set; }
    public List<ReservationLine> Lines { get; set; } = [];
}
public sealed class ReservationLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReservationId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
}
