using Meety.Nexus.Server.Hosting;
using Npgsql;

namespace Meety.Nexus.IntegrationTests;

/// <summary>The databases of the tests are copies of one migrated template: each must be what migrating an empty
/// database gives, and each its own.</summary>
public sealed class DatabaseTemplateTests(PostgresServer postgres)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateDatabaseAsync_IsWhatMigratingAnEmptyDatabaseGives()
    {
        string copy = await postgres.CreateDatabaseAsync();
        string migrated = await postgres.CreateEmptyDatabaseAsync();
        Assert.Equal(ExitCodes.Stopped, await PostgresServer.MigrateAsync(migrated));

        (string[] applied, string[] known) = await PostgresServer.MigrationsAsync(copy);
        Assert.Equal(known, applied);
        Assert.Equal(await SchemaAsync(migrated), await SchemaAsync(copy));
        // The same rows as after migrating, and no owner, keys or users of a server.
        Assert.Equal(await RowsAsync(migrated), await RowsAsync(copy));
        Assert.Equal(0L, await PostgresServer.ReadAsync<long>(copy, "SELECT count(*) FROM instance"));
    }

    [Fact]
    public async Task CreateDatabaseAsync_CopiesAreIsolated()
    {
        string first = await postgres.CreateDatabaseAsync();
        string second = await postgres.CreateDatabaseAsync();

        await PostgresServer.ExecuteAsync(first, "INSERT INTO instance (id, owner, since) VALUES (1, gen_random_uuid(), now())");
        await PostgresServer.ExecuteAsync(first, "CREATE TABLE only_here (id int)");

        Assert.Equal(0L, await PostgresServer.ReadAsync<long>(second, "SELECT count(*) FROM instance"));
        Assert.Equal(0L, await PostgresServer.ReadAsync<long>(second, "SELECT count(*) FROM pg_tables WHERE tablename = 'only_here'"));
        Assert.Equal(0L, await PostgresServer.ReadAsync<long>(await postgres.CreateDatabaseAsync(), "SELECT count(*) FROM instance"));
    }

    [Fact]
    public async Task CreateDatabaseAsync_ManyAtOnce_EachIsComplete()
    {
        string[] copies = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => postgres.CreateDatabaseAsync()));

        Assert.Equal(copies.Length, copies.Distinct().Count());
        int known = (await PostgresServer.MigrationsAsync(copies[0])).Known.Length;
        foreach (string copy in copies)
        {
            Assert.Equal(known, await PostgresServer.ReadAsync<long>(copy, "SELECT count(*) FROM \"__EFMigrationsHistory\""));
        }
    }

    /// <summary>A connection to the template would make every copy fail, and a change in it would reach all later tests.</summary>
    [Fact]
    public async Task Template_RefusesConnections()
    {
        string template = new NpgsqlConnectionStringBuilder(postgres.Admin) { Database = postgres.Template, Pooling = false }.ConnectionString;

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => PostgresServer.ExecuteAsync(template, "SELECT 1"));

        Assert.Equal(PostgresErrorCodes.ObjectNotInPrerequisiteState, refused.SqlState);
        Assert.True(await PostgresServer.ReadAsync<bool>(postgres.Admin, $"SELECT datistemplate FROM pg_database WHERE datname = '{postgres.Template}'"));
    }

    [Fact]
    public async Task CreateTemplateAsync_MigratingFails_DropsTheUnfinishedTemplate()
    {
        string? tried = null;

        await Assert.ThrowsAnyAsync<Exception>(() => PostgresServer.CreateTemplateAsync(postgres.Admin, connection =>
        {
            tried = connection;
            return Task.FromResult(ExitCodes.SchemaMismatch);
        }));

        string name = new NpgsqlConnectionStringBuilder(tried).Database!;
        Assert.StartsWith("nexus_template_", name, StringComparison.Ordinal);
        Assert.Equal(0L, await PostgresServer.ReadAsync<long>(postgres.Admin, $"SELECT count(*) FROM pg_database WHERE datname = '{name}'"));
    }

    /// <summary>Columns, indexes and constraints, sorted.</summary>
    private static Task<string> SchemaAsync(string connection) => PostgresServer.ReadAsync<string>(connection, """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT format('column %s.%s %s %s %s', table_name, column_name, data_type, is_nullable, column_default) AS line
            FROM information_schema.columns WHERE table_schema = 'public'
            UNION ALL SELECT 'index ' || indexdef FROM pg_indexes WHERE schemaname = 'public'
            UNION ALL SELECT format('constraint %s %s', conname, pg_get_constraintdef(c.oid))
            FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace WHERE n.nspname = 'public') AS schema
        """);

    /// <summary>The number of rows of each table. Their content differs only in the times that a migration sets with <c>now()</c>.</summary>
    private static async Task<Dictionary<string, long>> RowsAsync(string connection)
    {
        await using NpgsqlConnection database = new(connection);
        await database.OpenAsync(Cancelled);
        List<string> tables = [];
        await using (NpgsqlCommand list = new("SELECT tablename FROM pg_tables WHERE schemaname = 'public'", database))
        await using (NpgsqlDataReader reader = await list.ExecuteReaderAsync(Cancelled))
        {
            while (await reader.ReadAsync(Cancelled))
            {
                tables.Add(reader.GetString(0));
            }
        }

        Dictionary<string, long> rows = [];
        foreach (string table in tables)
        {
            await using NpgsqlCommand count = new($"SELECT count(*) FROM \"{table}\"", database);
            rows[table] = (long)(await count.ExecuteScalarAsync(Cancelled))!;
        }

        return rows;
    }
}
