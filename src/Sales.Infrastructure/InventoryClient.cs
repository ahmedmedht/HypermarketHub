using System.Net;
using System.Net.Http.Json;
using Sales.Application;
using Sales.Domain;
namespace Sales.Infrastructure;

public sealed class InventoryClient(HttpClient http) : IInventoryClient
{
    private sealed record ReservationResponse(List<PricedItem> Lines);
    public async Task<IReadOnlyList<PricedItem>?> Reserve(Order order, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync($"/internal/reservations/{order.Id}", new
        {
            Items = order.Lines.Select(x => new { x.ProductId, x.Quantity })
        }, ct);
        if (response.StatusCode == HttpStatusCode.Conflict)
            return null;
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ReservationResponse>(ct))?.Lines ?? throw new HttpRequestException("Invalid inventory response.");
    }
    public async Task Release(Guid id, CancellationToken ct)
    {
        using var response = await http.DeleteAsync($"/internal/reservations/{id}", ct);
        response.EnsureSuccessStatusCode();
    }
    public async Task FinalizeReservation(Guid id, CancellationToken ct)
    {
        using var response = await http.PutAsync($"/internal/reservations/{id}/finalize", null, ct);
        response.EnsureSuccessStatusCode();
    }
}
