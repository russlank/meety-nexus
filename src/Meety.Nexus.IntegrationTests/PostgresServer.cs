using Meety.Nexus.Server.Hosting;
using Meety.Nexus.Server.Storage;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit.Sdk;
using Xunit.v3;

[assembly: AssemblyFixture(typeof(Meety.Nexus.IntegrationTests.PostgresServer))]

// Each test has a database and a server of its own. Otherwise the tests of one class wait for each other.
[assembly: Parallelization(Mode = ParallelMode.All)]

namespace Meety.Nexus.IntegrationTests;

/// <summary>A real PostgreSQL for all tests; each test gets a database of its own, a copy of one template with all
/// migrations, which this run creates once and drops at the end. Uses the server named by NEXUS_IT_POSTGRES
/// (CI service), otherwise starts the pinned image with Docker. Without either the tests fail: most of what they
/// check exists only with a real PostgreSQL.</summary>
public sealed class PostgresServer : IAsyncLifetime
{
    /// <summary>Keep equal to the CI service image.</summary>
    public const string Image = "postgres:18.7";

    private PostgreSqlContainer? _container;
    private string _admin = string.Empty;

    public async ValueTask InitializeAsync()
    {
        string? external = Environment.GetEnvironmentVariable("NEXUS_IT_POSTGRES");
        if (!string.IsNullOrWhiteSpace(external))
        {
            _admin = external;
            await WaitUntilReadyAsync();
        }
        else
        {
            _container = new PostgreSqlBuilder(Image)
                .WithCommand("-c", "max_connections=300") // Many servers at once, each with connections of its own.
                .Build();
            await _container.StartAsync();
            _admin = _container.GetConnectionString();
        }

        // Otherwise it writes each file of each database on its own when it recovers from a crash, which
        // takes long with the many databases of the tests.
        await ExecuteAsync(_admin, "ALTER SYSTEM SET recovery_init_sync_method = syncfs");
        // Without waiting for the disk only when asked (TestGroups.Durable); otherwise as in production, also on a
        // server that a run before had switched.
        foreach (string setting in (string[])["fsync", "synchronous_commit", "full_page_writes"])
        {
            await ExecuteAsync(_admin, TestGroups.Durable ? $"ALTER SYSTEM RESET {setting}" : $"ALTER SYSTEM SET {setting} = off");
        }

        await ExecuteAsync(_admin, "SELECT pg_reload_conf()");
        Template = await CreateTemplateAsync(_admin, MigrateAsync);
    }

    /// <summary>The database that <see cref="CreateDatabaseAsync"/> copies: every migration of the server, nothing else.</summary>
    public string Template { get; private set; } = string.Empty;

    /// <summary>Connects as the administrator of the PostgreSQL server, not to a database of a test.</summary>
    internal string Admin => _admin;

    /// <summary>Creates a database with every migration of the server and returns its connection string. It is a
    /// copy of <see cref="Template"/>, made in a tenth of the time that migrating takes; a server still checks
    /// the migrations when it starts and takes the database over as with any other.</summary>
    public Task<string> CreateDatabaseAsync() => CreateAsync(_admin, Template);

    /// <summary>Creates an empty database, for the tests of a new installation and of migrating.</summary>
    public Task<string> CreateEmptyDatabaseAsync() => CreateAsync(_admin, template: null);

    /// <summary>Migrates an empty database with the server's own <c>migrate</c> command: no server starts, so the
    /// template holds no owner, keys or other state of a server. Then nobody may connect to it any more:
    /// PostgreSQL copies a database only while nobody uses it. An unfinished template is dropped again.</summary>
    /// <param name="admin">The administrator's connection.</param>
    /// <param name="migrate">Migrates the database of the connection string and returns the exit code.</param>
    /// <returns>The template's name.</returns>
    internal static async Task<string> CreateTemplateAsync(string admin, Func<string, Task<int>> migrate)
    {
        string connection = await CreateAsync(admin, template: null, prefix: "nexus_template_");
        string name = new NpgsqlConnectionStringBuilder(connection).Database!;
        try
        {
            int code = await migrate(connection);
            Assert.True(code == ExitCodes.Stopped, $"Migrating the template database ended with exit code {code}.");
            (string[] applied, string[] known) = await MigrationsAsync(connection);
            Assert.True(applied.SequenceEqual(known), $"The template database has the migrations {string.Join(", ", applied)}.");

            await ExecuteAsync(admin, $"ALTER DATABASE {name} WITH ALLOW_CONNECTIONS false IS_TEMPLATE true");
            await ExecuteAsync(admin, $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{name}'");
            return name;
        }
        catch
        {
            await DropAsync(admin, name);
            throw;
        }
    }

    /// <summary>The migrations applied to the database, and those of the server, both in their order.</summary>
    internal static async Task<(string[] Applied, string[] Known)> MigrationsAsync(string connection)
    {
        await using NexusDbContext database = new(new DbContextOptionsBuilder<NexusDbContext>().UseNpgsql(connection).Options);
        return ([.. await database.Database.GetAppliedMigrationsAsync()], [.. database.Database.GetMigrations()]);
    }

    /// <summary>The server's own command, as an operator runs it.</summary>
    internal static Task<int> MigrateAsync(string connection) =>
        NexusServer.RunAsync(["migrate", $"--Nexus:Database:ConnectionString={connection}"]);

    /// <summary>Drops a database of this test run, also a template, and whoever is still connected to it. Without a
    /// time limit: dropping waits for a checkpoint, which takes longer than the usual 30 seconds when the tests have
    /// written many databases to a slow disk.</summary>
    internal static async Task DropAsync(string admin, string name)
    {
        await using NpgsqlConnection connection = new(admin);
        await connection.OpenAsync();
        foreach (string sql in new[] { $"ALTER DATABASE {name} WITH IS_TEMPLATE false", $"DROP DATABASE {name} WITH (FORCE)" })
        {
            await using NpgsqlCommand command = new(sql, connection) { CommandTimeout = 0 };
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task<string> CreateAsync(string admin, string? template, string prefix = "nexus_")
    {
        string name = $"{prefix}{Guid.NewGuid():N}";
        await ExecuteAsync(admin, template is null ? $"CREATE DATABASE {name}" : $"CREATE DATABASE {name} TEMPLATE {template}");
        return new NpgsqlConnectionStringBuilder(admin) { Database = name, Pooling = false }.ConnectionString;
    }

    /// <summary>Writes everything to the disk, so that a crash afterwards replays only what follows. Each
    /// database of the earlier tests stays in the write-ahead log until the next checkpoint (several hundred
    /// MB), and replaying that can take longer than the tests wait on a slow disk. Call it before the test's
    /// own work: a checkpoint in a transaction also saves which transaction IDs are used.</summary>
    public Task CheckpointAsync() => ExecuteAsync(_admin, "CHECKPOINT");

    /// <summary>Kills one of PostgreSQL's processes, as a lack of memory would. PostgreSQL then ends all
    /// connections, forgets what was not written yet and recovers. Only for tests that run alone.</summary>
    /// <returns>When it answers again. With real writes to a disk that can take many seconds.</returns>
    public async Task CrashAsync()
    {
        // PostgreSQL may accept connections for a moment until it notices. This one shows that it has.
        await using NpgsqlConnection witness = new(new NpgsqlConnectionStringBuilder(_admin) { Pooling = false }.ConnectionString);
        await witness.OpenAsync();

        try
        {
            await ExecuteAsync(_admin, "COPY (SELECT 1) TO PROGRAM 'kill -9 $PPID'");
        }
        catch (NpgsqlException)
        {
            // Nobody answers any more.
        }

        await using NpgsqlCommand wait = new("SELECT pg_sleep(60)", witness) { CommandTimeout = 70 };
        await Assert.ThrowsAnyAsync<NpgsqlException>(() => wait.ExecuteNonQueryAsync());
        await WaitUntilReadyAsync();
    }

    public static async Task<int> ExecuteAsync(string connectionString, string sql)
    {
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(sql, connection);
        return await command.ExecuteNonQueryAsync();
    }

    public static async Task<T> ReadAsync<T>(string connectionString, string sql)
    {
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync(); // With all its databases.
        }
        else if (Template.Length > 0)
        {
            // A server of others: only the template is dropped; the databases of the tests stay, as before.
            await DropAsync(_admin, Template);
        }
    }

    private async Task WaitUntilReadyAsync()
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                await ExecuteAsync(_admin, "SELECT 1");
                return;
            }
            catch (NpgsqlException) when (attempt < 600)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100));
            }
        }
    }
}
