using System.Text.Json;
using Microsoft.Data.SqlClient;
using Xunit;

namespace HypermarketHub.SqlTests;

[Collection("sql")]
[Trait("Category", "Database")]
public sealed class SchemaContractTests(SqlFixture fixture)
{
    [Theory]
    [InlineData("Identity")]
    [InlineData("Inventory")]
    [InlineData("Sales")]
    public async Task ERD_snapshot_matches_actual_columns_keys_and_foreign_keys(string service)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "HypermarketHub.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root.FullName, "docs", "schema.json")));
        var tables = document.RootElement.GetProperty(service);
        var expectedColumns = new List<string>();
        var expectedForeignKeys = new List<string>();
        var expectedUnique = new List<string>();
        var expectedPrimary = new List<string>();
        foreach (var table in tables.EnumerateObject())
        {
            foreach (var c in table.Value.GetProperty("columns").EnumerateArray())
                expectedColumns.Add($"{table.Name}|{c.GetProperty("name").GetString()}|{c.GetProperty("type").GetString()}|{(c.GetProperty("nullable").GetBoolean() ? 1 : 0)}");
            foreach (var fk in table.Value.GetProperty("foreignKeys").EnumerateArray())
                expectedForeignKeys.Add($"{table.Name}|{fk.GetProperty("column").GetString()}|{fk.GetProperty("parentTable").GetString()}|{fk.GetProperty("parentColumn").GetString()}|{fk.GetProperty("onDelete").GetString()}");
            foreach (var index in table.Value.GetProperty("uniqueIndexes").EnumerateArray())
                expectedUnique.Add($"{table.Name}|{index.GetProperty("name").GetString()}|{string.Join(',', index.GetProperty("columns").EnumerateArray().Select(x => x.GetString()))}");
            expectedPrimary.Add($"{table.Name}|{string.Join(',', table.Value.GetProperty("primaryKey").EnumerateArray().Select(x => x.GetString()))}");
        }
        await using var connection = new SqlConnection(fixture.Connection(service));
        await connection.OpenAsync();
        var columns = await Rows(connection, """
            SELECT t.name+'|'+c.name+'|'+
            CASE WHEN ty.name='timestamp' THEN 'rowversion'
                 WHEN ty.name IN ('nvarchar','nchar') THEN ty.name+'('+CONVERT(varchar(10),c.max_length/2)+')'
                 WHEN ty.name IN ('varchar','char') THEN ty.name+'('+CONVERT(varchar(10),c.max_length)+')'
                 WHEN ty.name IN ('decimal','numeric') THEN ty.name+'('+CONVERT(varchar(10),c.precision)+','+CONVERT(varchar(10),c.scale)+')'
                 ELSE ty.name END+'|'+CONVERT(varchar(1),c.is_nullable)
            FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id JOIN sys.types ty ON ty.user_type_id=c.user_type_id
            WHERE t.is_ms_shipped=0
            """);
        var foreignKeys = await Rows(connection, """
            SELECT ct.name,cc.name,pt.name,pc.name,REPLACE(f.delete_referential_action_desc,'_',' ')
            FROM sys.foreign_keys f JOIN sys.foreign_key_columns fc ON fc.constraint_object_id=f.object_id
            JOIN sys.tables ct ON ct.object_id=fc.parent_object_id JOIN sys.columns cc ON cc.object_id=ct.object_id AND cc.column_id=fc.parent_column_id
            JOIN sys.tables pt ON pt.object_id=fc.referenced_object_id JOIN sys.columns pc ON pc.object_id=pt.object_id AND pc.column_id=fc.referenced_column_id
            """);
        var unique = await Rows(connection, """
            SELECT t.name+'|'+i.name+'|'+STRING_AGG(CONVERT(nvarchar(max),c.name),',') WITHIN GROUP (ORDER BY ic.key_ordinal)
            FROM sys.tables t JOIN sys.indexes i ON i.object_id=t.object_id JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
            JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
            WHERE i.is_unique=1 AND i.is_primary_key=0 AND ic.is_included_column=0 GROUP BY t.name,i.name
            """);
        var primary = await Rows(connection, """
            SELECT t.name+'|'+STRING_AGG(CONVERT(nvarchar(max),c.name),',') WITHIN GROUP (ORDER BY ic.key_ordinal)
            FROM sys.tables t JOIN sys.indexes i ON i.object_id=t.object_id JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
            JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
            WHERE i.is_primary_key=1 GROUP BY t.name
            """);
        Assert.Equal(expectedColumns.Order(StringComparer.Ordinal), columns.Order(StringComparer.Ordinal));
        Assert.Equal(expectedForeignKeys.Order(StringComparer.Ordinal), foreignKeys.Order(StringComparer.Ordinal));
        Assert.Equal(expectedUnique.Order(StringComparer.Ordinal), unique.Order(StringComparer.Ordinal));
        Assert.Equal(expectedPrimary.Order(StringComparer.Ordinal), primary.Order(StringComparer.Ordinal));
    }
    private static async Task<List<string>> Rows(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var result = new List<string>();
        while (await reader.ReadAsync())
            result.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(reader.GetString)));
        return result;
    }
}
