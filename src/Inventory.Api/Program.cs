using BuildingBlocks.Web;
using Inventory.Application;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddWebDefaults("Inventory");
builder.Services.AddDbContext<InventoryDb>(o => o.UseSqlServer(builder.Configuration.GetConnectionString("Database")));
builder.Services.AddScoped<IInventoryStore, InventoryStore>();
builder.Services.AddScoped<InventoryService>();
_ = WebDefaults.RequireServiceKey(builder.Configuration);
var app = builder.Build();
app.UseWebDefaults();
app.MapGet("/health/ready", async (InventoryDb db, CancellationToken ct) => await db.Database.CanConnectAsync(ct) ? Results.Ok() : Results.StatusCode(503));
var products = app.MapGroup("/api/v1/products").RequireAuthorization();
products.MapGet("/", (string? search, int? page, int? size, InventoryService store, CancellationToken ct) => store.List(search, page ?? 1, size ?? 20, ct));
products.MapGet("/{id:guid}", (Guid id, InventoryService store, CancellationToken ct) => store.Get(id, ct));
products.MapPost("/", async (ProductInput input, InventoryService service, CancellationToken ct) => { var p = await service.Create(input, ct); return Results.Created($"/api/v1/products/{p.Id}", p); }).RequireAuthorization("Employee");
products.MapPut("/{id:guid}", (Guid id, ProductEdit input, InventoryService store, CancellationToken ct) => store.Edit(id, input, ct)).RequireAuthorization("Employee");
products.MapPost("/{id:guid}/stock", (Guid id, StockInput input, InventoryService store, HttpContext ctx, CancellationToken ct) => store.Adjust(id, input, ctx.User.UserId(), ct)).RequireAuthorization("Employee");
products.MapGet("/{id:guid}/movements", (Guid id, int? page, InventoryService store, CancellationToken ct) => store.Movements(id, page ?? 1, ct)).RequireAuthorization("Employee");
app.MapPost("/internal/reservations/{id:guid}", async (Guid id, ReserveRequest input, HttpRequest req, IConfiguration config, InventoryService store, CancellationToken ct) =>
    !WebDefaults.HasServiceKey(req, config) ? Results.Unauthorized() : Results.Ok(await store.Reserve(id, input, ct)));
app.MapDelete("/internal/reservations/{id:guid}", async (Guid id, HttpRequest req, IConfiguration config, InventoryService store, CancellationToken ct) =>
{
    if (!WebDefaults.HasServiceKey(req, config))
        return Results.Unauthorized();
    await store.Release(id, ct);
    return Results.NoContent();
});
app.MapPut("/internal/reservations/{id:guid}/finalize", async (Guid id, HttpRequest req, IConfiguration config, InventoryService store, CancellationToken ct) =>
{
    if (!WebDefaults.HasServiceKey(req, config))
        return Results.Unauthorized();
    await store.FinalizeReservation(id, ct);
    return Results.NoContent();
});
app.Run();
public partial class Program;
