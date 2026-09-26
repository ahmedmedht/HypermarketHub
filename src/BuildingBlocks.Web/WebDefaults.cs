using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using BuildingBlocks.Core;
using BuildingBlocks.Validation;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Serilog;

namespace BuildingBlocks.Web;

public static class WebDefaults
{
    public static void AddWebDefaults(this WebApplicationBuilder builder, string service)
    {
        builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 64 * 1024);
        builder.Host.UseSerilog((_, config) => config.MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
            .Enrich.FromLogContext().Enrich.WithProperty("Service", service)
            .WriteTo.Console(new Serilog.Formatting.Json.JsonFormatter()));
        builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions["traceId"] = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier);
        builder.Services.AddExceptionHandler<SafeExceptionHandler>();
        builder.Services.AddOpenApi();
        builder.Services.AddHealthChecks();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(_ => new JwtValidationKey(builder.Configuration["Jwt:PublicKeyPath"]
            ?? throw new InvalidOperationException("Jwt:PublicKeyPath is required.")));
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<JwtValidationKey>((o, verificationKey) =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = verificationKey.Key,
                ValidateIssuer = true,
                ValidIssuer = "HypermarketHub.Identity",
                ValidateAudience = true,
                ValidAudience = "HypermarketHub",
                ValidateLifetime = true,
                RequireExpirationTime = true,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ClockSkew = TimeSpan.FromSeconds(15),
                NameClaimType = "sub",
                RoleClaimType = "role"
            };
        });
        var proxies = builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [];
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = proxies.Length == 0 ? ForwardedHeaders.None : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var address in proxies)
                options.KnownProxies.Add(System.Net.IPAddress.Parse(address));
        });
        builder.Services.AddAuthorization(o =>
        {
            o.AddPolicy("Employee", p => p.RequireRole(Roles.Owner, Roles.Staff));
            o.AddPolicy("Owner", p => p.RequireRole(Roles.Owner));
        });
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 180, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
    }

    public static void UseWebDefaults(this WebApplication app)
    {
        app.UseExceptionHandler();
        app.UseForwardedHeaders();
        app.Use(async (context, next) =>
        {
            var traceId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
            // Exception handling clears an unstarted response. Apply headers at
            // send time so error responses retain the same security/trace headers.
            context.Response.OnStarting(() =>
            {
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers["Cache-Control"] = "no-store";
                context.Response.Headers["X-Trace-Id"] = traceId;
                return Task.CompletedTask;
            });
            using var traceScope = Serilog.Context.LogContext.PushProperty("TraceId", traceId);
            if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing") && !context.Request.IsHttps)
            {
                context.Response.StatusCode = 400;
                return;
            }
            await next(context);
        });
        if (!app.Environment.IsDevelopment())
            app.UseHsts();
        app.UseSerilogRequestLogging();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapHealthChecks("/health/live");
        if (app.Environment.IsDevelopment())
            app.MapOpenApi();
    }

    public static Guid UserId(this ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) && id != Guid.Empty
        ? id : throw new RuleException(401, "Invalid subject claim.");

    public static string RequireServiceKey(IConfiguration config)
    {
        var key = config["Services:Key"];
        if (string.IsNullOrWhiteSpace(key) || key.Length < 32 || key.Distinct().Count() < 8)
            throw new InvalidOperationException("Services:Key must contain at least 32 characters and must not be a repeated-character placeholder.");
        return key;
    }

    public static bool HasServiceKey(HttpRequest request, IConfiguration config)
    {
        var expected = RequireServiceKey(config);
        var supplied = request.Headers["X-Service-Key"].ToString();
        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(expected)),
            SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(supplied)));
    }
}

internal sealed class SafeExceptionHandler(ILogger<SafeExceptionHandler> logger, IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken ct)
    {
        var status = error switch { InputValidationException => 400, RuleException rule => rule.Status, BadHttpRequestException bad => bad.StatusCode, _ => 500 };
        if (status == 500)
            logger.LogError("Unhandled request failure {ExceptionType}, trace {TraceId}", error.GetType().Name, context.TraceIdentifier);
        context.Response.StatusCode = status;
        var details = error is InputValidationException validation
            ? new Microsoft.AspNetCore.Mvc.ValidationProblemDetails(validation.Errors)
            : new Microsoft.AspNetCore.Mvc.ProblemDetails();
        details.Status = status;
        details.Title = status == 500 ? "An unexpected error occurred." : error.Message;
        details.Extensions["traceId"] = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = details
        });
    }
}
