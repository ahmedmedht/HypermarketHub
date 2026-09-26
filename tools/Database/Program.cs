using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using Identity.Infrastructure;
using Inventory.Infrastructure;
using Sales.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;

if (args.Length < 2 || args[0] is not ("export" or "apply")) throw new ArgumentException("Usage: Database export|apply <repository-root>. Apply reads DATABASE_SERVER and DATABASE_PREFIX.");
var root = Path.GetFullPath(args[1]);
var serviceNames = new[] { "Identity", "Inventory", "Sales" };
if (args[0] == "export")
{
    Directory.CreateDirectory(Path.Combine(root, "artifacts", "schema"));
    DbContext[] contexts = [new IdentityDb(new DbContextOptionsBuilder<IdentityDb>().UseSqlServer().Options), new InventoryDb(new DbContextOptionsBuilder<InventoryDb>().UseSqlServer().Options), new SalesDb(new DbContextOptionsBuilder<SalesDb>().UseSqlServer().Options)];
    for (var i = 0; i < contexts.Length; i++)
    {
        await File.WriteAllTextAsync(Path.Combine(root, "artifacts", "schema", $"{serviceNames[i]}.current.sql"), contexts[i].Database.GenerateCreateScript());
        await contexts[i].DisposeAsync();
    }
    Console.WriteLine("Exported SQL Server schemas.");
    return;
}
var source = Environment.GetEnvironmentVariable("DATABASE_SERVER") ?? throw new InvalidOperationException("DATABASE_SERVER must contain an administrative connection string without a database name.");
var prefix = Environment.GetEnvironmentVariable("DATABASE_PREFIX") ?? "HypermarketHub";
if (!Regex.IsMatch(prefix, "^[A-Za-z][A-Za-z0-9_]{0,45}$")) throw new ArgumentException("Invalid database prefix.");
foreach (var service in serviceNames)
{
    var name = $"{prefix}_{service}";
    var cs = new SqlConnectionStringBuilder(source) { InitialCatalog = "master" };
    await using (var master = new SqlConnection(cs.ConnectionString))
    {
        await master.OpenAsync();
        await using var command = new SqlCommand($"IF DB_ID(N'{name}') IS NULL CREATE DATABASE [{name}];", master);
        await command.ExecuteNonQueryAsync();
    }
    cs.InitialCatalog = name;
    await using var connection = new SqlConnection(cs.ConnectionString);
    await connection.OpenAsync();
    await using (var ledger = new SqlCommand("IF OBJECT_ID(N'dbo.SchemaVersions') IS NULL CREATE TABLE dbo.SchemaVersions (Name nvarchar(160) NOT NULL PRIMARY KEY, Hash char(64) NOT NULL, AppliedAt datetimeoffset NOT NULL DEFAULT SYSDATETIMEOFFSET());", connection))
        await ledger.ExecuteNonQueryAsync();
    foreach (var file in Directory.GetFiles(Path.Combine(root, "sql"), $"{service}.*.sql").Order())
    {
        var script = (await File.ReadAllTextAsync(file)).Replace("\r\n", "\n");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script)));
        await using var check = new SqlCommand("SELECT Hash FROM dbo.SchemaVersions WHERE Name=@name", connection);
        check.Parameters.AddWithValue("@name", Path.GetFileName(file));
        var old = await check.ExecuteScalarAsync();
        if (old is string previous)
        {
            // Accept the original Windows newline encoding, then persist the
            // canonical checksum so Git checkouts do not appear to alter SQL.
            var windowsHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script.Replace("\n", "\r\n"))));
            if (previous != hash && previous != windowsHash)
                throw new InvalidOperationException("Applied migration checksum changed: " + Path.GetFileName(file));
            if (previous != hash)
            {
                await using var normalize = new SqlCommand("UPDATE dbo.SchemaVersions SET Hash=@hash WHERE Name=@name", connection);
                normalize.Parameters.AddWithValue("@hash", hash);
                normalize.Parameters.AddWithValue("@name", Path.GetFileName(file));
                await normalize.ExecuteNonQueryAsync();
            }
            continue;
        }
        using var tx = connection.BeginTransaction();
        foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            await using var command = new SqlCommand(batch, connection, tx);
            await command.ExecuteNonQueryAsync();
        }
        await using var record = new SqlCommand("INSERT dbo.SchemaVersions(Name,Hash) VALUES(@name,@hash)", connection, tx);
        record.Parameters.AddWithValue("@name", Path.GetFileName(file));
        record.Parameters.AddWithValue("@hash", hash);
        await record.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        Console.WriteLine($"Applied {Path.GetFileName(file)} to {name}.");
    }
    if (service == "Inventory" && args.Contains("--sample"))
    {
        await using var sample = new SqlCommand(await File.ReadAllTextAsync(Path.Combine(root, "sql", "sample-data.sql")), connection);
        await sample.ExecuteNonQueryAsync();
    }
    var appPassword = Environment.GetEnvironmentVariable($"APP_{service.ToUpperInvariant()}_PASSWORD");
    if (!string.IsNullOrEmpty(appPassword))
    {
        if (appPassword.Length < 24)
            throw new InvalidOperationException("Application database passwords must be at least 24 characters.");
        var login = $"{prefix}_{service}_App";
        var escaped = appPassword.Replace("'", "''");
        await using var grant = new SqlCommand($"""
            IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name=N'{login}')
                CREATE LOGIN [{login}] WITH PASSWORD=N'{escaped}', CHECK_POLICY=ON;
            IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name=N'{login}')
                CREATE USER [{login}] FOR LOGIN [{login}];
            ALTER ROLE db_datareader ADD MEMBER [{login}];
            ALTER ROLE db_datawriter ADD MEMBER [{login}];
            """, connection);
        await grant.ExecuteNonQueryAsync();
    }
}
