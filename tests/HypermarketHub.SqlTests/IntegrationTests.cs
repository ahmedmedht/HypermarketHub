using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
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
public sealed class IntegrationTests(SqlFixture fixture)
{
    private static readonly string Password = "Strong-Test!Password927";
    private AuthService Auth(IdentityDb db) => new(db, new PasswordHasher<Account>(Options.Create(new PasswordHasherOptions { IterationCount = 210_000 })), new TokenIssuer(Path.Combine(fixture.KeyDirectory, "private.pem")));
    private async Task<TokenPair> Tokens(string role)
    {
        await using var db = fixture.IdentityDb();
        var auth = Auth(db);
        var email = Guid.NewGuid() + "@example.test";
        await auth.Register(new(email, Password, "Test user"), role, default);
        return await auth.Login(new(email, Password), default);
    }
    private static HttpClient WithToken(HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
    private async Task<Product> Product(int stock)
    {
        await using var db = fixture.InventoryDb();
        var p = Inventory.Domain.Product.Create(Guid.NewGuid().ToString("N"), "Test Milk", "Dairy", 55);
        p.Adjust(stock);
        db.Products.Add(p);
        await db.SaveChangesAsync();
        return p;
    }

    [Fact]
    public async Task Jwt_and_roles_are_enforced_at_http_boundary()
    {
        var anonymous = fixture.Inventory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/products/")).StatusCode);
        var customer = WithToken(fixture.Inventory.CreateClient(), (await Tokens(Roles.Customer)).AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await customer.GetAsync("/api/v1/products/")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.PostAsJsonAsync("/api/v1/products/", new ProductInput("123", "Milk", "Dairy", 55))).StatusCode);
        var staff = WithToken(fixture.Inventory.CreateClient(), (await Tokens(Roles.Staff)).AccessToken);
        Assert.Equal(HttpStatusCode.Created, (await staff.PostAsJsonAsync("/api/v1/products/", new ProductInput(Guid.NewGuid().ToString("N"), "Milk", "Dairy", 55))).StatusCode);
        var users = WithToken(fixture.Identity.CreateClient(), (await Tokens(Roles.Staff)).AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await users.GetAsync("/api/v1/users/")).StatusCode);
    }
    [Fact]
    public async Task Public_registration_cannot_self_assign_owner()
    {
        var client = fixture.Identity.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            Email = Guid.NewGuid() + "@example.test",
            Password,
            DisplayName = "Untrusted",
            Role = "Owner"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("Customer", (await response.Content.ReadFromJsonAsync<AccountView>())!.Role);
    }
    [Fact]
    public async Task Tampered_token_and_missing_internal_key_are_rejected()
    {
        var pair = await Tokens(Roles.Customer);
        var parts = pair.AccessToken.Split('.');
        parts[1] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"sub\":\"attacker\",\"role\":\"Owner\"}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var client = WithToken(fixture.Inventory.CreateClient(), string.Join('.', parts));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/products/")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Inventory.CreateClient().DeleteAsync("/internal/reservations/" + Guid.NewGuid())).StatusCode);
    }
    [Fact]
    public async Task Refresh_replay_revokes_the_entire_family()
    {
        var first = await Tokens(Roles.Customer);
        await using var db1 = fixture.IdentityDb();
        var second = await Auth(db1).Refresh(first.RefreshToken, default);
        await using var db2 = fixture.IdentityDb();
        await Assert.ThrowsAsync<RuleException>(() => Auth(db2).Refresh(first.RefreshToken, default));
        await using var db3 = fixture.IdentityDb();
        await Assert.ThrowsAsync<RuleException>(() => Auth(db3).Refresh(second.RefreshToken, default));
        Assert.DoesNotContain(await db3.RefreshSessions.ToListAsync(), s => s.TokenHash == first.RefreshToken);
    }
    [Fact]
    public async Task Five_bad_passwords_lock_the_account_even_with_correct_password()
    {
        var email = Guid.NewGuid() + "@example.test";
        await using (var db = fixture.IdentityDb())
            await Auth(db).Register(new(email, Password, "Lockout"), Roles.Customer, default);
        for (var i = 0; i < 5; i++)
        {
            await using var db = fixture.IdentityDb();
            await Assert.ThrowsAsync<RuleException>(() => Auth(db).Login(new(email, "wrong"), default));
        }
        await using var final = fixture.IdentityDb();
        await Assert.ThrowsAsync<RuleException>(() => Auth(final).Login(new(email, Password), default));
    }
    [Fact]
    public async Task Reservation_retry_and_release_never_double_adjust_stock()
    {
        var p = await Product(10);
        var id = Guid.NewGuid();
        var request = new ReserveRequest([new(p.Id, 3)]);
        for (var i = 0; i < 2; i++)
        {
            await using var db = fixture.InventoryDb();
            await new InventoryService(new InventoryStore(db)).Reserve(id, request, default);
        }
        await using (var check = fixture.InventoryDb())
            Assert.Equal(7, (await check.Products.FindAsync(p.Id))!.Stock);
        for (var i = 0; i < 2; i++)
        {
            await using var db = fixture.InventoryDb();
            await new InventoryService(new InventoryStore(db)).Release(id, default);
        }
        await using var final = fixture.InventoryDb();
        Assert.Equal(10, (await final.Products.FindAsync(p.Id))!.Stock);
    }
    [Fact]
    public async Task Cancellation_tombstone_blocks_late_reservation()
    {
        var p = await Product(10);
        var id = Guid.NewGuid();
        await using (var db = fixture.InventoryDb())
            await new InventoryService(new InventoryStore(db)).Release(id, default);
        await using var next = fixture.InventoryDb();
        await Assert.ThrowsAsync<RuleException>(() => new InventoryService(new InventoryStore(next)).Reserve(id, new([new(p.Id, 2)]), default));
        Assert.Equal(10, (await next.Products.FindAsync(p.Id))!.Stock);
    }
    [Fact]
    public async Task Multi_product_failure_rolls_back_all_stock_changes()
    {
        var p = await Product(10);
        var empty = await Product(1);
        await using (var db = fixture.InventoryDb())
            await Assert.ThrowsAsync<RuleException>(() => new InventoryService(new InventoryStore(db)).Reserve(Guid.NewGuid(), new([new(p.Id, 2), new(empty.Id, 2)]), default));
        await using var check = fixture.InventoryDb();
        Assert.Equal(10, (await check.Products.FindAsync(p.Id))!.Stock);
    }
    [Fact]
    public async Task Concurrent_checkouts_cannot_oversell()
    {
        var p = await Product(1);
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var db = fixture.InventoryDb();
            try
            {
                await new InventoryService(new InventoryStore(db)).Reserve(Guid.NewGuid(), new([new(p.Id, 1)]), default);
                return true;
            }
            catch (RuleException) { return false; }
            // EF can wrap a deadlock in DbUpdateException or an execution-strategy
            // InvalidOperationException. Only SQL's explicit deadlock victim is an
            // expected losing attempt; unrelated failures must still fail the test.
            catch (Exception ex) when (ex.GetBaseException() is Microsoft.Data.SqlClient.SqlException { Number: 1205 }) { return false; }
        }));
        Assert.Single(outcomes, x => x);
        await using var check = fixture.InventoryDb();
        Assert.Equal(0, (await check.Products.FindAsync(p.Id))!.Stock);
    }
    [Fact]
    public async Task Stale_stock_version_returns_conflict()
    {
        var p = await Product(10);
        var old = Convert.ToBase64String(p.Version);
        await using (var db = fixture.InventoryDb())
            await new InventoryService(new InventoryStore(db)).Adjust(p.Id, new(1, "Receipt", old), Guid.NewGuid(), default);
        await using var stale = fixture.InventoryDb();
        var error = await Assert.ThrowsAsync<RuleException>(() => new InventoryService(new InventoryStore(stale)).Adjust(p.Id, new(1, "Receipt", old), Guid.NewGuid(), default));
        Assert.Equal(409, error.Status);
    }
    [Fact]
    public async Task Customer_cannot_read_another_customers_order()
    {
        await using var db = fixture.SalesDb();
        var order = Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", 100, [new OrderLine { ProductId = Guid.NewGuid(), Quantity = 1 }]);
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        var client = WithToken(fixture.Sales.CreateClient(), (await Tokens(Roles.Customer)).AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/orders/" + order.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/v1/orders/{order.Id}/cancel", null)).StatusCode);
    }
    [Fact]
    public async Task Concurrent_idempotent_requests_create_one_order()
    {
        var user = Guid.NewGuid();
        var key = Guid.NewGuid();
        var input = new CheckoutInput([new(Guid.NewGuid(), 1)], 100);
        var orders = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ => { await using var db = fixture.SalesDb(); return await new OrderService(new OrderStore(db)).Checkout(user, key, input, default); }));
        Assert.Single(orders.Select(x => x.Id).Distinct());
    }
    [Fact]
    public async Task Crash_after_reservation_is_recovered_without_second_deduction()
    {
        var p = await Product(10);
        Order order;
        await using (var db = fixture.SalesDb())
        {
            order = Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", 100, [new OrderLine { ProductId = p.Id, Quantity = 1 }]);
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        }
        // Inventory committed, then Sales lost its process before saving confirmation.
        await using (var db = fixture.InventoryDb())
            await new InventoryService(new InventoryStore(db)).Reserve(order.Id, new([new(p.Id, 1)]), default);
        var http = fixture.Inventory.CreateClient();
        http.DefaultRequestHeaders.Add("X-Service-Key", fixture.ServiceKey);
        await using (var db = fixture.SalesDb())
            await new OrderCoordinator(new OrderStore(db), new InventoryClient(http)).Process(order.Id, default);
        await using var sales = fixture.SalesDb();
        Assert.Equal(OrderStatus.Confirmed, (await sales.Orders.FindAsync(order.Id))!.Status);
        await using var inventory = fixture.InventoryDb();
        Assert.Equal(9, (await inventory.Products.FindAsync(p.Id))!.Stock);
    }

    [Fact]
    public async Task Finalized_reservation_cannot_restore_sold_stock()
    {
        var p = await Product(10);
        var id = Guid.NewGuid();
        await using (var db = fixture.InventoryDb())
            await new InventoryService(new InventoryStore(db)).Reserve(id, new([new(p.Id, 2)]), default);
        for (var i = 0; i < 2; i++)
        {
            await using var db = fixture.InventoryDb();
            await new InventoryService(new InventoryStore(db)).FinalizeReservation(id, default);
        }
        await using (var db = fixture.InventoryDb())
            await Assert.ThrowsAsync<RuleException>(() => new InventoryService(new InventoryStore(db)).Release(id, default));
        await using var check = fixture.InventoryDb();
        Assert.Equal(8, (await check.Products.FindAsync(p.Id))!.Stock);
    }
    [Fact]
    public async Task Disabled_account_cannot_login_or_refresh()
    {
        var email = Guid.NewGuid() + "@example.test";
        AccountView user;
        TokenPair pair;
        await using (var db = fixture.IdentityDb())
        {
            var auth = Auth(db);
            user = await auth.Register(new(email, Password, "Disabled"), Roles.Customer, default);
            pair = await auth.Login(new(email, Password), default);
        }
        await using (var db = fixture.IdentityDb())
            await Auth(db).SetActive(user.Id, false, Guid.NewGuid(), default);
        await using (var db = fixture.IdentityDb())
            await Assert.ThrowsAsync<RuleException>(() => Auth(db).Login(new(email, Password), default));
        await using (var db = fixture.IdentityDb())
            await Assert.ThrowsAsync<RuleException>(() => Auth(db).Refresh(pair.RefreshToken, default));
    }

    [Fact]
    public async Task Receipt_leaves_room_for_a_cancellable_reservation()
    {
        var p = await Product(10_000_000);
        var id = Guid.NewGuid();
        await using (var db = fixture.InventoryDb())
            await new InventoryService(new InventoryStore(db)).Reserve(id, new([new(p.Id, 1000)]), default);
        await using (var db = fixture.InventoryDb())
        {
            var current = await new InventoryService(new InventoryStore(db)).Get(p.Id, default);
            await Assert.ThrowsAsync<RuleException>(() => new InventoryService(new InventoryStore(db)).Adjust(p.Id, new(1, "Receipt", current.Version), Guid.NewGuid(), default));
        }
        await using (var db = fixture.InventoryDb())
            await new InventoryService(new InventoryStore(db)).FinalizeReservation(id, default);
        await using (var db = fixture.InventoryDb())
        {
            var current = await new InventoryService(new InventoryStore(db)).Get(p.Id, default);
            await new InventoryService(new InventoryStore(db)).Adjust(p.Id, new(1000, "Receipt after sale", current.Version), Guid.NewGuid(), default);
        }
    }
}

