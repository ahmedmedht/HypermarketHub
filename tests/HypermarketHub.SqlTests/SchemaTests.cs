using Inventory.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HypermarketHub.SqlTests;

[Collection("sql")]
[Trait("Category", "Database")]
public sealed class SchemaTests(SqlFixture fixture)
{
    [Theory]
    [InlineData(-1)]
    [InlineData(10000001)]
    public async Task SQL_check_constraint_rejects_invalid_stock_even_outside_the_domain(int stock)
    {
        await using var db = fixture.InventoryDb();
        var product = Product.Create(Guid.NewGuid().ToString("N"), "Constraint test", "Tests", 1);
        db.Products.Add(product);
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Products SET Stock={stock} WHERE Id={product.Id}"));
        Assert.Equal(547, error.Number);
        Assert.Equal(0, (await db.Products.AsNoTracking().SingleAsync(x => x.Id == product.Id)).Stock);
    }

    [Fact]
    public async Task SQL_unique_index_protects_barcodes()
    {
        await using var db = fixture.InventoryDb();
        var barcode = Guid.NewGuid().ToString("N");
        db.Products.Add(Product.Create(barcode, "First", "Tests", 1));
        await db.SaveChangesAsync();
        db.Products.Add(Product.Create(barcode, "Duplicate", "Tests", 1));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains(((SqlException)error.InnerException!).Number, new[] { 2601, 2627 });
    }

    [Fact]
    public async Task Migration_002_adds_finalization_with_safe_default()
    {
        await using var db = fixture.InventoryDb();
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Reservations(Id, RequestHash, Released) VALUES({id}, {"hash"}, {false})");
        Assert.False((await db.Reservations.AsNoTracking().SingleAsync(x => x.Id == id)).Finalized);
    }
}

