using Inventory.Domain;
using Microsoft.EntityFrameworkCore;
namespace Inventory.Infrastructure;

public sealed class InventoryDb(DbContextOptions<InventoryDb> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Product>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Barcode).HasMaxLength(32);
            e.HasIndex(x => x.Barcode).IsUnique();
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Category).HasMaxLength(80);
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => { t.HasCheckConstraint("CK_Product_Stock", "[Stock] >= 0 AND [Stock] <= 10000000"); t.HasCheckConstraint("CK_Product_Price", "[Price] > 0"); });
        });
        m.Entity<StockMovement>(e => { e.HasKey(x => x.Id); e.Property(x => x.Reason).HasMaxLength(240); e.HasIndex(x => new { x.ProductId, x.CreatedAt }); e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict); });
        m.Entity<Reservation>(e => { e.HasKey(x => x.Id); e.Property(x => x.RequestHash).HasMaxLength(64); e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.ReservationId); });
        m.Entity<ReservationLine>(e => { e.HasKey(x => x.Id); e.Property(x => x.ProductName).HasMaxLength(120); e.Property(x => x.UnitPrice).HasPrecision(18, 2); e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict); });
    }
}
