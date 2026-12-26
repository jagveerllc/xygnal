using Npgsql;

namespace Xygnal.Tests;

// CI supplies credentials for a disposable server. Never use the app connection by default.
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("XYGNAL_TEST_POSTGRES")))
            Skip = "Set XYGNAL_TEST_POSTGRES to a disposable PostgreSQL server with CREATE DATABASE.";
    }
}

public sealed class PostgresFixture : IAsyncDisposable
{
    private readonly DbContextOptions<XygnalDbContext> options;
    private readonly string admin;
    private readonly string name = $"xygnal_test_{Guid.NewGuid():N}";

    public string ConnectionString { get; }

    private PostgresFixture()
    {
        var settings = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("XYGNAL_TEST_POSTGRES")
            ?? throw new InvalidOperationException("Set XYGNAL_TEST_POSTGRES before starting database tests."))
            { Database = "postgres", Pooling = false };
        admin = settings.ConnectionString;
        settings.Database = name;
        ConnectionString = settings.ConnectionString;
        options = new DbContextOptionsBuilder<XygnalDbContext>().UseNpgsql(ConnectionString).Options;
    }

    internal static async Task<PostgresFixture> CreateAsync()
    {
        var fixture = new PostgresFixture();
        await fixture.ExecuteAsync($"CREATE DATABASE {fixture.name}");
        try
        {
            await using var db = fixture.Open();
            await db.Database.MigrateAsync();
            return fixture;
        }
        catch
        {
            await fixture.DisposeAsync();
            throw;
        }
    }

    public XygnalDbContext Open() => new(options);

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync() => await ExecuteAsync($"DROP DATABASE {name}");
}
