using System.Security.Cryptography;
using Dropline.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed class DatabaseFixture : IAsyncLifetime
{
    private PostgreSqlContainer? container;
    public NpgsqlDataSource Api { get; private set; } = null!;
    public NpgsqlDataSource Worker { get; private set; } = null!;
    public NpgsqlDataSource Owner { get; private set; } = null!;
    public string ApiConnection { get; private set; } = null!;
    public string WorkerConnection { get; private set; } = null!;
    public DbContextOptions<ReservationDb> Options { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var port = Environment.GetEnvironmentVariable("DROPLINE_TEST_PORT");
        string admin;
        if (port is null)
        {
            container = new PostgreSqlBuilder("postgres:18-alpine").Build();
            await container.StartAsync();
            admin = container.GetConnectionString();
        }
        else
        {
            admin = new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1", Port = int.Parse(port), Database = "postgres", Username = "postgres",
                Password = Environment.GetEnvironmentVariable("DROPLINE_TEST_PASSWORD")
                    ?? throw new InvalidOperationException("Missing ephemeral password.")
            }.ConnectionString;
        }

        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        async Task<string> CreateLogin(string role)
        {
            // Inputs are fixed role names and a fresh hex password in an isolated test cluster.
            var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await using var cmd = new NpgsqlCommand(
                $"CREATE ROLE {role} LOGIN PASSWORD '{secret}'", connection, transaction);
            await cmd.ExecuteNonQueryAsync();
            return new NpgsqlConnectionStringBuilder(admin)
            {
                Username = role, Password = secret, MaxPoolSize = 32, CommandTimeout = 15
            }.ConnectionString;
        }

        var owner = await CreateLogin("dropline_migrator");
        ApiConnection = await CreateLogin("dropline_api");
        WorkerConnection = await CreateLogin("dropline_worker");
        await using var grants = new NpgsqlCommand("""
            REVOKE CREATE ON SCHEMA public FROM PUBLIC;
            GRANT USAGE, CREATE ON SCHEMA public TO dropline_migrator;
            CREATE SCHEMA identity AUTHORIZATION dropline_migrator;
            CREATE SCHEMA audit AUTHORIZATION dropline_migrator;
            GRANT USAGE ON SCHEMA public TO dropline_api, dropline_worker;
            ALTER DEFAULT PRIVILEGES FOR ROLE dropline_migrator REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
            """, connection, transaction);
        await grants.ExecuteNonQueryAsync();
        await transaction.CommitAsync();

        Options = new DbContextOptionsBuilder<ReservationDb>().UseNpgsql(owner).Options;
        await using var db = new ReservationDb(Options);
        await db.Database.MigrateAsync();
        Api = NpgsqlDataSource.Create(ApiConnection);
        Worker = NpgsqlDataSource.Create(WorkerConnection);
        Owner = NpgsqlDataSource.Create(owner);
    }

    public async Task DisposeAsync()
    {
        if (Api is not null) await Api.DisposeAsync();
        if (Worker is not null) await Worker.DisposeAsync();
        if (Owner is not null) await Owner.DisposeAsync();
        if (container is not null) await container.DisposeAsync();
    }
}
