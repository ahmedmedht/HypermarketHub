using BuildingBlocks.Core;
using BuildingBlocks.Web;
using Identity.Application;
using Identity.Domain;
using Identity.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddWebDefaults("Identity");
builder.Services.AddDbContext<IdentityDb>(o => o.UseSqlServer(builder.Configuration.GetConnectionString("Database")));
builder.Services.Configure<PasswordHasherOptions>(o => o.IterationCount = 210_000);
builder.Services.AddScoped<IPasswordHasher<Account>, PasswordHasher<Account>>();
builder.Services.AddSingleton(_ => new TokenIssuer(builder.Configuration["Jwt:PrivateKeyPath"] ?? throw new InvalidOperationException("Jwt:PrivateKeyPath is required.")));
builder.Services.AddScoped<IAuthService, AuthService>();
var app = builder.Build();
if (args.Contains("--bootstrap-owner"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<IdentityDb>();
    if (await db.Accounts.AnyAsync(x => x.Role == Roles.Owner))
    {
        if (args.Contains("--if-missing"))
            return;
        throw new InvalidOperationException("An owner already exists.");
    }
    var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
    await auth.Register(new RegisterInput(builder.Configuration["Bootstrap:Email"] ?? "", builder.Configuration["Bootstrap:Password"] ?? "", "Store Owner"), Roles.Owner, default);
    return;
}
app.UseWebDefaults();
app.MapGet("/health/ready", async (IdentityDb db, CancellationToken ct) => await db.Database.CanConnectAsync(ct) ? Results.Ok() : Results.StatusCode(503));
var authApi = app.MapGroup("/api/v1/auth").RequireRateLimiting("auth");
authApi.MapPost("/register", async (RegisterInput input, IAuthService auth, CancellationToken ct) => Results.Created("/api/v1/auth/me", await auth.Register(input, Roles.Customer, ct)));
authApi.MapPost("/login", (LoginInput input, IAuthService auth, CancellationToken ct) => auth.Login(input, ct));
authApi.MapPost("/refresh", (RefreshInput input, IAuthService auth, CancellationToken ct) => auth.Refresh(input.RefreshToken, ct));
authApi.MapPost("/logout", async (RefreshInput input, IAuthService auth, CancellationToken ct) => { await auth.Logout(input.RefreshToken, ct); return Results.NoContent(); });
authApi.MapGet("/me", (HttpContext context, IAuthService auth, CancellationToken ct) => auth.Me(context.User.UserId(), ct)).RequireAuthorization();
var users = app.MapGroup("/api/v1/users").RequireAuthorization("Owner");
users.MapGet("/", (int? page, IAuthService auth, CancellationToken ct) => auth.List(page ?? 1, ct));
users.MapPost("/staff", async (RegisterInput input, IAuthService auth, CancellationToken ct) => Results.Created("/api/v1/users", await auth.Register(input, Roles.Staff, ct)));
users.MapPatch("/{id:guid}/status", async (Guid id, StatusInput input, HttpContext ctx, IAuthService auth, CancellationToken ct) => { await auth.SetActive(id, input.Active, ctx.User.UserId(), ct); return Results.NoContent(); });
app.Run();
public sealed record StatusInput(bool Active);
public partial class Program;
