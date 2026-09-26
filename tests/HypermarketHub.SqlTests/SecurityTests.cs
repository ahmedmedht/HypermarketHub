using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using BuildingBlocks.Core;
using BuildingBlocks.Web;
using Identity.Domain;
using Identity.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace HypermarketHub.SqlTests;

[Collection("sql")]
[Trait("Category", "Security")]
public sealed class SecurityTests(SqlFixture fixture)
{
    private string Token(string role = Roles.Staff)
    {
        using var issuer = new TokenIssuer(Path.Combine(fixture.KeyDirectory, "private.pem"));
        return issuer.Issue(Account.Create("test@example.test", "Test", role));
    }

    [Theory]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expired")]
    [InlineData("key")]
    public async Task Jwt_rejects_invalid_security_attributes(string defect)
    {
        using var rsa = RSA.Create(2048);
        if (defect != "key")
            rsa.ImportFromPem(await File.ReadAllTextAsync(Path.Combine(fixture.KeyDirectory, "private.pem")));
        var token = new JwtSecurityToken(defect == "issuer" ? "other" : "HypermarketHub.Identity",
            defect == "audience" ? "other" : "HypermarketHub", [new Claim("sub", Guid.NewGuid().ToString()), new Claim("role", Roles.Owner)],
            DateTime.UtcNow.AddHours(-1), defect == "expired" ? DateTime.UtcNow.AddMinutes(-1) : DateTime.UtcNow.AddMinutes(5),
            new SigningCredentials(new RsaSecurityKey(rsa) { CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } }, SecurityAlgorithms.RsaSha256));
        using var client = fixture.Inventory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/products/")).StatusCode);
    }

    [Fact]
    public async Task Invalid_input_returns_field_errors_and_trace_without_stack()
    {
        using var client = fixture.Inventory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token());
        using var response = await client.PostAsJsonAsync("/api/v1/products/", new { barcode = "", name = "", category = "", price = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("Price", out _));
        Assert.Equal(response.Headers.GetValues("X-Trace-Id").Single(), body.RootElement.GetProperty("traceId").GetString());
        Assert.False(body.RootElement.TryGetProperty("stackTrace", out _));
    }

    [Fact]
    public async Task Spoofed_forwarded_https_is_not_trusted_by_default()
    {
        await using var host = fixture.Inventory.WithWebHostBuilder(b => b.UseEnvironment("Production"));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task Authentication_endpoint_has_a_separate_rate_limit()
    {
        await using var host = fixture.Identity.WithWebHostBuilder(_ => { });
        using var client = host.CreateClient();
        for (var i = 0; i < 20; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Theory]
    [InlineData("locked")]
    [InlineData("disabled")]
    public async Task Inactive_accounts_still_verify_password_before_rejection(string condition)
    {
        await using var db = fixture.IdentityDb();
        var account = Account.Create(Guid.NewGuid() + "@example.test", "Timing test", Roles.Customer);
        account.SetPasswordHash("test-hash");
        if (condition == "disabled")
            account.SetActive(false, Guid.NewGuid());
        else
            for (var i = 0; i < 5; i++)
                account.RecordFailedLogin(DateTimeOffset.UtcNow);
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        using var issuer = new TokenIssuer(Path.Combine(fixture.KeyDirectory, "private.pem"));
        var hasher = new CountingHasher();
        await Assert.ThrowsAsync<RuleException>(() => new AuthService(db, hasher, issuer).Login(new(account.Email, "Example!Password923"), default));
        Assert.Equal(1, hasher.Verifications);
    }

    [Fact]
    public void Container_disposes_the_validation_RSA()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_ => new JwtValidationKey(Path.Combine(fixture.KeyDirectory, "public.pem")));
        var provider = services.BuildServiceProvider();
        var key = provider.GetRequiredService<JwtValidationKey>();
        provider.Dispose();
        Assert.Throws<ObjectDisposedException>(() => key.Key.Rsa.ExportParameters(false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Weak_service_keys_fail_configuration(string value)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Services:Key"] = value }).Build();
        Assert.Throws<InvalidOperationException>(() => WebDefaults.RequireServiceKey(config));
    }

    private sealed class CountingHasher : IPasswordHasher<Account>
    {
        public int Verifications { get; private set; }
        public string HashPassword(Account user, string password) => "test-hash";
        public PasswordVerificationResult VerifyHashedPassword(Account user, string hashedPassword, string providedPassword)
        { Verifications++; return PasswordVerificationResult.Success; }
    }
}
