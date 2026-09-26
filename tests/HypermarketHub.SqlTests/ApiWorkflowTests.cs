using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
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
using Xunit;

namespace HypermarketHub.SqlTests;

[Collection("sql")]
[Trait("Category", "Integration")]
public sealed class ApiWorkflowTests(SqlFixture fixture)
{
    private const string Password = "Example!Password923";
    private string Token(string role)
    {
        using var issuer = new TokenIssuer(Path.Combine(fixture.KeyDirectory, "private.pem"));
        return issuer.Issue(Account.Create("api@example.test", "API Test", role));
    }
    private static HttpClient Bearer(HttpClient http, string token) { http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token); return http; }

    [Fact]
    public async Task Identity_register_login_profile_refresh_logout_round_trip()
    {
        await using var host = fixture.Identity.WithWebHostBuilder(_ => { });
        using var http = host.CreateClient();
        var email = Guid.NewGuid() + "@example.test";
        using var registered = await http.PostAsJsonAsync("/api/v1/auth/register", new RegisterInput(email, Password, "API Customer"));
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        var account = (await registered.Content.ReadFromJsonAsync<AccountView>())!;
        Assert.Equal(Roles.Customer, account.Role);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync("/api/v1/auth/register", new RegisterInput(email.ToUpperInvariant(), Password, "Duplicate"))).StatusCode);
        var pair = (await (await http.PostAsJsonAsync("/api/v1/auth/login", new LoginInput(email, Password))).Content.ReadFromJsonAsync<TokenPair>())!;
        Bearer(http, pair.AccessToken);
        Assert.Equal(account.Id, (await http.GetFromJsonAsync<AccountView>("/api/v1/auth/me"))!.Id);
        var rotated = (await (await http.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshInput(pair.RefreshToken))).Content.ReadFromJsonAsync<TokenPair>())!;
        Assert.NotEqual(pair.RefreshToken, rotated.RefreshToken);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsJsonAsync("/api/v1/auth/logout", new RefreshInput(rotated.RefreshToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshInput(rotated.RefreshToken))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsJsonAsync("/api/v1/auth/logout", new RefreshInput(rotated.RefreshToken))).StatusCode);
    }

    [Fact]
    public async Task Owner_administers_staff_and_account_listing_without_password_fields()
    {
        using var http = Bearer(fixture.Identity.CreateClient(), Token(Roles.Owner));
        var email = Guid.NewGuid() + "@example.test";
        using var created = await http.PostAsJsonAsync("/api/v1/users/staff", new RegisterInput(email, Password, "Staff Member"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var account = (await created.Content.ReadFromJsonAsync<AccountView>())!;
        Assert.Equal(Roles.Staff, account.Role);
        using var disabled = await http.PatchAsJsonAsync($"/api/v1/users/{account.Id}/status", new { active = false });
        Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
        await using (var db = fixture.IdentityDb())
            Assert.False((await db.Accounts.FindAsync(account.Id))!.Active);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PatchAsJsonAsync($"/api/v1/users/{account.Id}/status", new { active = true })).StatusCode);
        using var listing = await http.GetAsync("/api/v1/users/?page=1");
        Assert.Equal(HttpStatusCode.OK, listing.StatusCode);
        Assert.DoesNotContain("password", await listing.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/v1/users/?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PatchAsJsonAsync($"/api/v1/users/{Guid.NewGuid()}/status", new { active = false })).StatusCode);
    }

    [Fact]
    public async Task Inventory_create_edit_search_receive_and_ledger_round_trip()
    {
        using var http = Bearer(fixture.Inventory.CreateClient(), Token(Roles.Staff));
        var barcode = Guid.NewGuid().ToString("N");
        var input = new ProductInput(barcode, "Unique " + barcode, "Tests", 10.25m);
        using var created = await http.PostAsJsonAsync("/api/v1/products/", input);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.NotNull(created.Headers.Location);
        var p = (await created.Content.ReadFromJsonAsync<ProductView>())!;
        Assert.Equal(8, Convert.FromBase64String(p.Version).Length);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync("/api/v1/products/", input)).StatusCode);
        var edit = new ProductEdit("Edited " + barcode, "New category", 20, true, p.Version);
        using var edited = await http.PutAsJsonAsync($"/api/v1/products/{p.Id}", edit);
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var current = (await edited.Content.ReadFromJsonAsync<ProductView>())!;
        Assert.NotEqual(p.Version, current.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PutAsJsonAsync($"/api/v1/products/{p.Id}", edit)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync($"/api/v1/products/{p.Id}/stock", new StockInput(7, "Integration receipt", current.Version))).StatusCode);
        var read = (await http.GetFromJsonAsync<ProductView>($"/api/v1/products/{p.Id}"))!;
        Assert.Equal(7, read.Stock);
        Assert.Equal(20, read.Price);
        Assert.Single((await http.GetFromJsonAsync<List<ProductView>>($"/api/v1/products/?search={barcode}&page=1&size=10"))!);
        var movement = Assert.Single((await http.GetFromJsonAsync<List<StockMovement>>($"/api/v1/products/{p.Id}/movements"))!);
        Assert.Equal(7, movement.Delta);
        Assert.NotEqual(Guid.Empty, movement.ActorId);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/v1/products/{Guid.NewGuid()}")).StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/v1/products/?page=0", 400)]
    [InlineData("GET", "/api/v1/products/?size=101", 400)]
    [InlineData("GET", "/api/v1/products/00000000-0000-0000-0000-000000000001/movements?page=0", 400)]
    public async Task Inventory_query_boundaries_return_documented_errors(string method, string path, int status)
    {
        using var http = Bearer(fixture.Inventory.CreateClient(), Token(Roles.Staff));
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        Assert.Equal(status, (int)(await http.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Internal_reserve_release_and_finalize_contracts_are_persisted()
    {
        await using var db = fixture.InventoryDb();
        var product = Product.Create(Guid.NewGuid().ToString("N"), "Internal test", "Tests", 10);
        product.Adjust(10);
        db.Products.Add(product);
        await db.SaveChangesAsync();
        using var http = fixture.Inventory.CreateClient();
        http.DefaultRequestHeaders.Add("X-Service-Key", fixture.ServiceKey);
        var id = Guid.NewGuid();
        var path = $"/internal/reservations/{id}";
        var input = new ReserveRequest([new(product.Id, 2)]);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync(path, input)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync(path, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync(path, new ReserveRequest([new(product.Id, 3)]))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync(path, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PutAsync(path + "/finalize", null)).StatusCode);
        path = $"/internal/reservations/{Guid.NewGuid()}";
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync(path, input)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsync(path + "/finalize", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsync(path + "/finalize", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.DeleteAsync(path)).StatusCode);
        await using var check = fixture.InventoryDb();
        Assert.Equal(8, (await check.Products.FindAsync(product.Id))!.Stock);
    }

    [Fact]
    public async Task Sales_create_read_list_cancel_and_employee_fulfill_round_trip()
    {
        using var customer = Bearer(fixture.Sales.CreateClient(), Token(Roles.Customer));
        var input = new CheckoutInput([new(Guid.NewGuid(), 1)], 100);
        Assert.Equal(HttpStatusCode.BadRequest, (await customer.PostAsJsonAsync("/api/v1/orders/", input)).StatusCode);
        customer.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var submitted = await customer.PostAsJsonAsync("/api/v1/orders/", input);
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        Assert.NotNull(submitted.Headers.Location);
        var order = (await submitted.Content.ReadFromJsonAsync<OrderView>())!;
        Assert.Equal("Pending", order.Status);
        Assert.Equal(order.Id, (await customer.GetFromJsonAsync<OrderView>($"/api/v1/orders/{order.Id}"))!.Id);
        Assert.Contains((await customer.GetFromJsonAsync<List<OrderView>>("/api/v1/orders/"))!, x => x.Id == order.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await customer.GetAsync("/api/v1/orders/?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/v1/orders/all")).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await customer.PostAsync($"/api/v1/orders/{order.Id}/cancel", null)).StatusCode);
        await using (var db = fixture.SalesDb())
            Assert.Equal(OrderStatus.CancellationPending, (await db.Orders.FindAsync(order.Id))!.Status);
        using var staff = Bearer(fixture.Sales.CreateClient(), Token(Roles.Staff));
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/api/v1/orders/all")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await staff.PostAsync($"/api/v1/orders/{order.Id}/fulfill", null)).StatusCode);
        await using var sales = fixture.SalesDb();
        var confirmed = Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", 100, [new OrderLine { ProductId = Guid.NewGuid(), Quantity = 1 }]);
        confirmed.Confirm([new(confirmed.Lines[0].ProductId, "Milk", 10, 1)]);
        sales.Orders.Add(confirmed);
        await sales.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Accepted, (await staff.PostAsync($"/api/v1/orders/{confirmed.Id}/fulfill", null)).StatusCode);
        await sales.Entry(confirmed).ReloadAsync();
        Assert.Equal(OrderStatus.FulfillmentPending, confirmed.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.PostAsync($"/api/v1/orders/{Guid.NewGuid()}/fulfill", null)).StatusCode);
    }
}
