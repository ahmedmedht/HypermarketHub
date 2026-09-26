extern alias IdentityHost;
extern alias InventoryHost;
extern alias SalesHost;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Identity.Infrastructure;
using Inventory.Infrastructure;
using Sales.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HypermarketHub.SqlTests;

[CollectionDefinition("sql", DisableParallelization = true)]
public sealed class SqlCollection : ICollectionFixture<SqlFixture>;

public sealed class SqlFixture : IAsyncLifetime
{
    public string Prefix { get; } = "HH_Test_" + Guid.NewGuid().ToString("N");
    public string Server { get; } = Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION") ?? throw new InvalidOperationException("Set TEST_SQL_CONNECTION to a SQL Server master connection; integration tests never silently skip.");
    public string KeyDirectory { get; } = Path.Combine(Path.GetTempPath(), "HH_keys_" + Guid.NewGuid().ToString("N"));
    public string ServiceKey { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public WebApplicationFactory<IdentityHost::Program> Identity { get; private set; } = null!;
    public WebApplicationFactory<InventoryHost::Program> Inventory { get; private set; } = null!;
    public WebApplicationFactory<SalesHost::Program> Sales { get; private set; } = null!;
    public string Connection(string service) => new SqlConnectionStringBuilder(Server) { InitialCatalog = Prefix + "_" + service }.ConnectionString;
    public IdentityDb IdentityDb() => new(new DbContextOptionsBuilder<IdentityDb>().UseSqlServer(Connection("Identity")).Options);
    public InventoryDb InventoryDb() => new(new DbContextOptionsBuilder<InventoryDb>().UseSqlServer(Connection("Inventory")).Options);
    public SalesDb SalesDb() => new(new DbContextOptionsBuilder<SalesDb>().UseSqlServer(Connection("Sales")).Options);
    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(KeyDirectory);
        using var rsa = RSA.Create(3072);
        await File.WriteAllTextAsync(Path.Combine(KeyDirectory, "private.pem"), rsa.ExportPkcs8PrivateKeyPem());
        await File.WriteAllTextAsync(Path.Combine(KeyDirectory, "public.pem"), rsa.ExportSubjectPublicKeyInfoPem());
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "HypermarketHub.sln")))
            root = root.Parent;
        if (root is null)
            throw new InvalidOperationException("Repository root not found.");
        foreach (var service in new[] { "Identity", "Inventory", "Sales" })
        {
            await using var master = new SqlConnection(new SqlConnectionStringBuilder(Server) { InitialCatalog = "master" }.ConnectionString);
            await master.OpenAsync();
            await using var create = new SqlCommand($"CREATE DATABASE [{Prefix}_{service}]", master);
            await create.ExecuteNonQueryAsync();
            await using var database = new SqlConnection(Connection(service));
            await database.OpenAsync();
            var sql = string.Join("\nGO\n", await Task.WhenAll(Directory.GetFiles(Path.Combine(root.FullName, "sql"), $"{service}.*.sql").Order().Select(file => File.ReadAllTextAsync(file))));
            foreach (var batch in Regex.Split(sql, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                await using var command = new SqlCommand(batch, database);
                await command.ExecuteNonQueryAsync();
            }
        }
        Identity = new WebApplicationFactory<IdentityHost::Program>().WithWebHostBuilder(b => Configure(b, "Identity"));
        Inventory = new WebApplicationFactory<InventoryHost::Program>().WithWebHostBuilder(b => Configure(b, "Inventory"));
        Sales = new WebApplicationFactory<SalesHost::Program>().WithWebHostBuilder(b => Configure(b, "Sales"));
    }
    private void Configure(IWebHostBuilder builder, string service)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Database", Connection(service));
        builder.UseSetting("Jwt:PublicKeyPath", Path.Combine(KeyDirectory, "public.pem"));
        builder.UseSetting("Jwt:PrivateKeyPath", Path.Combine(KeyDirectory, "private.pem"));
        builder.UseSetting("Services:Key", ServiceKey);
        builder.UseSetting("Services:InventoryUrl", "http://localhost");
    }
    public async Task DisposeAsync()
    {
        if (Identity is not null)
            await Identity.DisposeAsync();
        if (Inventory is not null)
            await Inventory.DisposeAsync();
        if (Sales is not null)
            await Sales.DisposeAsync();
        SqlConnection.ClearAllPools();
        foreach (var service in new[] { "Identity", "Inventory", "Sales" })
        {
            // Names are generated by this fixture, never accepted from user input.
            var name = Prefix + "_" + service;
            if (!Regex.IsMatch(name, "^HH_Test_[a-f0-9]{32}_(Identity|Inventory|Sales)$"))
                throw new InvalidOperationException("Unsafe test database name.");
            await using var master = new SqlConnection(new SqlConnectionStringBuilder(Server) { InitialCatalog = "master" }.ConnectionString);
            await master.OpenAsync();
            await using var drop = new SqlCommand($"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END", master);
            await drop.ExecuteNonQueryAsync();
        }
        foreach (var file in new[] { "private.pem", "public.pem" })
            File.Delete(Path.Combine(KeyDirectory, file));
        Directory.Delete(KeyDirectory);
    }
}
