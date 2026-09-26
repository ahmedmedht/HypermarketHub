using BuildingBlocks.Core;
using BuildingBlocks.Web;
using Sales.Api;
using Sales.Application;
using Sales.Infrastructure;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddWebDefaults("Sales");
builder.Services.AddDbContext<SalesDb>(o => o.UseSqlServer(builder.Configuration.GetConnectionString("Database")));
builder.Services.AddScoped<IOrderStore, OrderStore>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<OrderCoordinator>();
var serviceKey = WebDefaults.RequireServiceKey(builder.Configuration);
builder.Services.AddHttpClient<IInventoryClient, InventoryClient>(http =>
{
    http.BaseAddress = new Uri(builder.Configuration["Services:InventoryUrl"] ?? throw new InvalidOperationException("Inventory URL is required."));
    http.Timeout = TimeSpan.FromSeconds(10);
    http.DefaultRequestHeaders.Add("X-Service-Key", serviceKey);
});
if (!builder.Environment.IsEnvironment("Testing")) builder.Services.AddHostedService<RecoveryWorker>();
var app = builder.Build();
app.UseWebDefaults();
app.MapGet("/health/ready", async (SalesDb db, CancellationToken ct) => await db.Database.CanConnectAsync(ct) ? Results.Ok() : Results.StatusCode(503));
var orders = app.MapGroup("/api/v1/orders").RequireAuthorization();
orders.MapPost("/", async (CheckoutInput input, HttpContext ctx, OrderService service, CancellationToken ct) =>
{
    Guard.Against(!Guid.TryParse(ctx.Request.Headers["Idempotency-Key"], out var key) || key == Guid.Empty, "Idempotency-Key must be a non-empty UUID.");
    var order = await service.Checkout(ctx.User.UserId(), key, input, ct);
    return Results.Accepted($"/api/v1/orders/{order.Id}", order);
});
orders.MapGet("/", (int? page, HttpContext ctx, IOrderStore store, CancellationToken ct) => store.List(ctx.User.UserId(), page ?? 1, ct));
orders.MapGet("/all", (int? page, IOrderStore store, CancellationToken ct) => store.List(null, page ?? 1, ct)).RequireAuthorization("Employee");
orders.MapGet("/{id:guid}", async (Guid id, HttpContext ctx, OrderService service, CancellationToken ct) => OrderView.From(await service.Accessible(id, ctx.User.UserId(), ctx.User.IsInRole(Roles.Owner) || ctx.User.IsInRole(Roles.Staff), ct)));
orders.MapPost("/{id:guid}/cancel", async (Guid id, HttpContext ctx, OrderService service, CancellationToken ct) =>
{
    await service.Cancel(id, ctx.User.UserId(), ctx.User.IsInRole(Roles.Owner) || ctx.User.IsInRole(Roles.Staff), ct);
    return Results.Accepted($"/api/v1/orders/{id}");
});
orders.MapPost("/{id:guid}/fulfill", async (Guid id, OrderService service, CancellationToken ct) => { await service.Fulfill(id, ct); return Results.Accepted($"/api/v1/orders/{id}"); }).RequireAuthorization("Employee");
app.Run();
public partial class Program;
