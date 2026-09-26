using Sales.Domain;
using Microsoft.EntityFrameworkCore;
namespace Sales.Infrastructure;

public sealed class SalesDb(DbContextOptions<SalesDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Order>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.CustomerId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.RequestHash).HasMaxLength(64);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.FailureReason).HasMaxLength(240);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.Property(x => x.MaximumTotal).HasPrecision(18, 2);
            e.Property(x => x.Version).IsRowVersion();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.OrderId);
            e.HasMany(x => x.Events).WithOne().HasForeignKey(x => x.OrderId);
        });
        m.Entity<OrderLine>(e => { e.HasKey(x => x.Id); e.Property(x => x.ProductName).HasMaxLength(120); e.Property(x => x.UnitPrice).HasPrecision(18, 2); e.HasIndex(x => new { x.OrderId, x.ProductId }).IsUnique(); });
        m.Entity<OrderEvent>(e => { e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.Action).HasMaxLength(80); });
    }
}
