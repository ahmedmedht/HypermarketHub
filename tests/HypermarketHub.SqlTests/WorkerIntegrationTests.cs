using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Diagnostics;
using BuildingBlocks.Core;
using Identity.Domain;
using Identity.Infrastructure;
using Inventory.Domain;
using Sales.Application;
using Sales.Domain;
using Sales.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HypermarketHub.SqlTests;

[Collection("sql")]
[Trait("Category", "Integration")]
public sealed class WorkerIntegrationTests(SqlFixture fixture)
{
    [Fact]
    public async Task Actual_background_worker_retries_transient_HTTP_failure_and_confirms_durable_order()
    {
        await using var inventory = fixture.InventoryDb();
        var product = Product.Create(Guid.NewGuid().ToString("N"), "Worker Milk", "Tests", 10);
        product.Adjust(4);
        inventory.Products.Add(product);
        await inventory.SaveChangesAsync();
        var fault = new FailFirstReservationHandler(product.Id) { InnerHandler = fixture.Inventory.Server.CreateHandler() };
        await using var host = fixture.Sales.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); // Starts the real hosted worker.
            builder.ConfigureServices(services => services.AddHttpClient<IInventoryClient, InventoryClient>().ConfigurePrimaryHttpMessageHandler(() => fault));
        });
        using var client = host.CreateClient();
        using var issuer = new TokenIssuer(Path.Combine(fixture.KeyDirectory, "private.pem"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issuer.Issue(Account.Create("worker@example.test", "Worker", Roles.Customer)));
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.PostAsJsonAsync("/api/v1/orders/", new CheckoutInput([new(product.Id, 1)], 100));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = (await response.Content.ReadFromJsonAsync<OrderView>())!;
        var watch = Stopwatch.StartNew();
        Order? persisted = null;
        while (watch.Elapsed < TimeSpan.FromSeconds(25))
        {
            await using var db = fixture.SalesDb();
            persisted = await db.Orders.AsNoTracking().SingleAsync(x => x.Id == accepted.Id);
            if (persisted.Status == OrderStatus.Confirmed)
                break;
            await Task.Delay(100);
        }
        Assert.Equal(OrderStatus.Confirmed, persisted!.Status);
        Assert.Equal(1, persisted.Attempts);
        Assert.Equal(1, fault.Failures);
        await inventory.Entry(product).ReloadAsync();
        Assert.Equal(3, product.Stock);
    }

    private sealed class FailFirstReservationHandler(Guid productId) : DelegatingHandler
    {
        private int failures;
        public int Failures => failures;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Post && request.Content is not null
                && (await request.Content.ReadAsStringAsync(ct)).Contains(productId.ToString(), StringComparison.OrdinalIgnoreCase)
                && Interlocked.CompareExchange(ref failures, 1, 0) == 0)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return await base.SendAsync(request, ct);
        }
    }
}
