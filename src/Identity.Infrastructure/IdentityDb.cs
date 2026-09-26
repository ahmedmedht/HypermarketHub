using Identity.Domain;
using Microsoft.EntityFrameworkCore;
namespace Identity.Infrastructure;

public sealed class IdentityDb(DbContextOptions<IdentityDb> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<RefreshSession> RefreshSessions => Set<RefreshSession>();
    public DbSet<SecurityEvent> SecurityEvents => Set<SecurityEvent>();
    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Account>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasMaxLength(254);
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(100);
            e.Property(x => x.PasswordHash).HasMaxLength(512);
            e.Property(x => x.Role).HasMaxLength(16);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("CK_Account_Role", "[Role] IN ('Owner','Staff','Customer')"));
        });
        m.Entity<RefreshSession>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.FamilyId);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<SecurityEvent>(e => { e.HasKey(x => x.Id); e.Property(x => x.Action).HasMaxLength(80); e.HasIndex(x => new { x.AccountId, x.CreatedAt }); });
    }
}
