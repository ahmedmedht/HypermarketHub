using BuildingBlocks.Core;
using Identity.Application;
using Identity.Domain;
using Identity.Infrastructure;
using Inventory.Application;
using Inventory.Domain;
using Inventory.Infrastructure;
using Sales.Application;
using Sales.Domain;
using Sales.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace HypermarketHub.SqlTests;

[Collection("sql")]
[Trait("Category", "Integration")]
public sealed class PersistenceWorkflowTests(SqlFixture fixture) : IDisposable
{
    private readonly TokenIssuer issuer = new(Path.Combine(fixture.KeyDirectory, "private.pem"));
    private const string Password = "Example!Password923";
    private static PasswordHasher<Account> Hasher(int iterations = 210_000) => new(Options.Create(new PasswordHasherOptions { IterationCount = iterations }));
    private AuthService Auth(IdentityDb db) => new(db, Hasher(), issuer);
    public void Dispose() => issuer.Dispose();

    [Fact]
    public async Task Successful_login_upgrades_old_hash_and_clears_failed_attempts()
    {
        await using var db = fixture.IdentityDb();
        var account = Account.Create(Guid.NewGuid() + "@example.test", "Legacy", Roles.Customer);
        account.SetPasswordHash(Hasher(10_000).HashPassword(account, Password));
        account.RecordFailedLogin(DateTimeOffset.UtcNow);
        var oldHash = account.PasswordHash;
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        await Auth(db).Login(new(account.Email, Password), default);
        await using var check = fixture.IdentityDb();
        var saved = (await check.Accounts.FindAsync(account.Id))!;
        Assert.NotEqual(oldHash, saved.PasswordHash);
        Assert.Equal(0, saved.FailedAttempts);
        Assert.Equal(PasswordVerificationResult.Success, Hasher().VerifyHashedPassword(saved, saved.PasswordHash, Password));
        Assert.Contains(await check.SecurityEvents.Where(x => x.AccountId == saved.Id).ToListAsync(), x => x.Action == "LoginSucceeded");
    }

    [Fact]
    public async Task Expired_refresh_cannot_create_a_replacement()
    {
        await using var db = fixture.IdentityDb();
        var email = Guid.NewGuid() + "@example.test";
        var auth = Auth(db);
        var account = await auth.Register(new(email, Password, "Expiry"), Roles.Customer, default);
        var pair = await auth.Login(new(email, Password), default);
        var session = await db.RefreshSessions.SingleAsync(x => x.AccountId == account.Id);
        session.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        Assert.Equal(401, (await Assert.ThrowsAsync<RuleException>(() => auth.Refresh(pair.RefreshToken, default))).Status);
        Assert.Single(await db.RefreshSessions.Where(x => x.AccountId == account.Id).ToListAsync());
    }

    [Fact]
    public async Task Logout_revokes_only_the_target_family_and_unknown_token_is_safe()
    {
        await using var db = fixture.IdentityDb();
        var email = Guid.NewGuid() + "@example.test";
        var auth = Auth(db);
        await auth.Register(new(email, Password, "Sessions"), Roles.Customer, default);
        var first = await auth.Login(new(email, Password), default);
        var second = await auth.Login(new(email, Password), default);
        await auth.Logout(first.RefreshToken, default);
        await auth.Logout("unknown-high-entropy-token", default);
        db.ChangeTracker.Clear();
        await Assert.ThrowsAsync<RuleException>(() => auth.Refresh(first.RefreshToken, default));
        db.ChangeTracker.Clear();
        Assert.NotEmpty((await auth.Refresh(second.RefreshToken, default)).AccessToken);
    }

    [Fact]
    public async Task Unknown_login_and_missing_profile_use_generic_unauthorized()
    {
        await using var db = fixture.IdentityDb();
        var auth = Auth(db);
        var error = await Assert.ThrowsAsync<RuleException>(() => auth.Login(new(Guid.NewGuid() + "@example.test", Password), default));
        Assert.Equal(401, error.Status);
        Assert.Equal("Invalid credentials.", error.Message);
        Assert.Equal(401, (await Assert.ThrowsAsync<RuleException>(() => auth.Me(Guid.NewGuid(), default))).Status);
    }

    [Fact]
    public async Task Owner_and_self_status_changes_are_rejected_without_audit_write()
    {
        await using var db = fixture.IdentityDb();
        var auth = Auth(db);
        var owner = await auth.Register(new(Guid.NewGuid() + "@example.test", Password, "Owner"), Roles.Owner, default);
        var staff = await auth.Register(new(Guid.NewGuid() + "@example.test", Password, "Staff"), Roles.Staff, default);
        await Assert.ThrowsAsync<RuleException>(() => auth.SetActive(owner.Id, false, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<RuleException>(() => auth.SetActive(staff.Id, false, staff.Id, default));
        Assert.DoesNotContain(await db.SecurityEvents.ToListAsync(), x => x.AccountId == owner.Id && x.Action == "AccountDisabled");
        Assert.True((await auth.Me(owner.Id, default)).Active);
    }

    [Fact]
    public async Task Price_ceiling_rejection_restores_stock_before_rejected_status()
    {
        var (product, order) = await NewOrder(5);
        await Process(order.Id);
        await using (var db = fixture.SalesDb())
            Assert.Equal(OrderStatus.CancellationPending, (await db.Orders.FindAsync(order.Id))!.Status);
        await Process(order.Id);
        await using (var db = fixture.SalesDb())
            Assert.Equal(OrderStatus.Rejected, (await db.Orders.FindAsync(order.Id))!.Status);
        await using var inventory = fixture.InventoryDb();
        Assert.Equal(10, (await inventory.Products.FindAsync(product.Id))!.Stock);
    }

    [Fact]
    public async Task Lost_finalization_acknowledgement_recovers_without_stock_restore()
    {
        var (product, order) = await NewOrder(100);
        await Process(order.Id);
        await using (var db = fixture.SalesDb())
        { var stored = await new OrderStore(db).Find(order.Id, default); stored!.Fulfill(); await db.SaveChangesAsync(); }
        await using (var db = fixture.InventoryDb())
            await new InventoryService(new InventoryStore(db)).FinalizeReservation(order.Id, default);
        await Process(order.Id);
        await Process(order.Id);
        await using (var db = fixture.SalesDb())
            Assert.Equal(OrderStatus.Fulfilled, (await db.Orders.FindAsync(order.Id))!.Status);
        await using var inventory = fixture.InventoryDb();
        Assert.Equal(9, (await inventory.Products.FindAsync(product.Id))!.Stock);
    }

    [Fact]
    public async Task Concurrent_order_state_writers_detect_stale_rowversion()
    {
        var (_, order) = await NewOrder(100);
        await Process(order.Id);
        await using var first = fixture.SalesDb();
        await using var second = fixture.SalesDb();
        var a = await new OrderStore(first).Find(order.Id, default);
        var b = await new OrderStore(second).Find(order.Id, default);
        a!.Cancel();
        await first.SaveChangesAsync();
        b!.Fulfill();
        Assert.Equal(409, (await Assert.ThrowsAsync<RuleException>(() => new OrderStore(second).Save(default))).Status);
        await using var check = fixture.SalesDb();
        Assert.Equal(OrderStatus.CancellationPending, (await check.Orders.FindAsync(order.Id))!.Status);
    }

    [Fact]
    public async Task Pending_query_excludes_future_and_terminal_work_and_lists_filter_customer()
    {
        await using var db = fixture.SalesDb();
        var customer = Guid.NewGuid();
        Order Make() => Order.Create(customer, Guid.NewGuid(), "hash", 100, [new OrderLine { ProductId = Guid.NewGuid(), Quantity = 1 }]);
        var due = Make();
        var future = Make();
        future.RetryLater(DateTimeOffset.UtcNow.AddDays(1), .5);
        var terminal = Make();
        terminal.Reject();
        db.AddRange(due, future, terminal);
        await db.SaveChangesAsync();
        var store = new OrderStore(db);
        var ids = await store.Pending(default);
        Assert.Contains(due.Id, ids);
        Assert.DoesNotContain(future.Id, ids);
        Assert.DoesNotContain(terminal.Id, ids);
        Assert.Equal(3, (await store.List(customer, 1, default)).Count);
        Assert.Empty(await store.List(Guid.NewGuid(), 1, default));
        await Assert.ThrowsAsync<RuleException>(() => store.List(customer, 0, default));
    }

    private async Task<(Product Product, Order Order)> NewOrder(decimal maximum)
    {
        await using var inventory = fixture.InventoryDb();
        var product = Product.Create(Guid.NewGuid().ToString("N"), "Recovery Milk", "Tests", 10);
        product.Adjust(10);
        inventory.Products.Add(product);
        await inventory.SaveChangesAsync();
        await using var sales = fixture.SalesDb();
        var order = Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", maximum, [new OrderLine { ProductId = product.Id, Quantity = 1 }]);
        sales.Orders.Add(order);
        await sales.SaveChangesAsync();
        return (product, order);
    }
    private async Task Process(Guid id)
    {
        using var http = fixture.Inventory.CreateClient();
        http.DefaultRequestHeaders.Add("X-Service-Key", fixture.ServiceKey);
        await using var sales = fixture.SalesDb();
        await new OrderCoordinator(new OrderStore(sales), new InventoryClient(http)).Process(id, default);
    }
}
