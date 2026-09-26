using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Sales.Domain;
using Sales.Infrastructure;
using Xunit;

namespace HypermarketHub.SqlTests;

// Consumer-side wire tests. Provider compatibility is also exercised by the
// real Inventory host in Crash_after_reservation_is_recovered_without_second_deduction.
[Trait("Category", "Contract")]
public sealed class ContractTests
{
    private static Order NewOrder() => Order.Create(Guid.NewGuid(), Guid.NewGuid(), "hash", 100,
        [new OrderLine { ProductId = Guid.NewGuid(), Quantity = 2 }]);

    [Fact]
    public async Task Reservation_request_and_price_response_match_the_wire_contract()
    {
        var order = NewOrder();
        using var http = new HttpClient(new Stub(async request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal($"/internal/reservations/{order.Id}", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var item = body.RootElement.GetProperty("items")[0];
            Assert.Equal(order.Lines[0].ProductId, item.GetProperty("productId").GetGuid());
            Assert.Equal(2, item.GetProperty("quantity").GetInt32());
            Assert.False(item.TryGetProperty("unitPrice", out _));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { lines = new[] { new { productId = order.Lines[0].ProductId, productName = "Milk", unitPrice = 25.50m, quantity = 2 } } })
            };
        }))
        { BaseAddress = new Uri("http://inventory.test") };
        var result = await new InventoryClient(http).Reserve(order, default);
        var line = Assert.Single(result!);
        Assert.Equal(25.50m, line.UnitPrice);
        order.Confirm(result!);
        Assert.Equal(51m, order.Total);
    }

    [Theory]
    [InlineData(409, true)]
    [InlineData(401, false)]
    [InlineData(500, false)]
    [InlineData(503, false)]
    public async Task Only_conflict_means_business_rejection(int status, bool rejection)
    {
        using var http = new HttpClient(new Stub(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)))) { BaseAddress = new Uri("http://inventory.test") };
        var client = new InventoryClient(http);
        if (rejection)
            Assert.Null(await client.Reserve(NewOrder(), default));
        else
            await Assert.ThrowsAsync<HttpRequestException>(() => client.Reserve(NewOrder(), default));
    }

    [Fact]
    public async Task Missing_response_lines_are_a_dependency_failure()
    {
        using var http = new HttpClient(new Stub(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { }) }))) { BaseAddress = new Uri("http://inventory.test") };
        await Assert.ThrowsAsync<HttpRequestException>(() => new InventoryClient(http).Reserve(NewOrder(), default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Compensation_and_finalization_use_stable_order_id(bool finalize)
    {
        var id = Guid.NewGuid();
        using var http = new HttpClient(new Stub(request =>
        {
            Assert.Equal(finalize ? HttpMethod.Put : HttpMethod.Delete, request.Method);
            Assert.Equal($"/internal/reservations/{id}" + (finalize ? "/finalize" : ""), request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }))
        { BaseAddress = new Uri("http://inventory.test") };
        var client = new InventoryClient(http);
        if (finalize)
            await client.FinalizeReservation(id, default);
        else
            await client.Release(id, default);
    }

    private sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
}
