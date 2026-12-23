using Dropline.Local;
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

        var roles = await DisposableDatabase.InstallAsync(admin);
        // The upgrade case needs a separate history without downgrading the shared fixture.
        await using (var bootstrap = new NpgsqlConnection(admin))
        {
            await bootstrap.OpenAsync();
            await using var create = new NpgsqlCommand(
                "CREATE DATABASE dropline_upgrade OWNER dropline_migrator", bootstrap);
            await create.ExecuteNonQueryAsync();
        }
        ApiConnection = roles.Api;
        WorkerConnection = roles.Worker;
        var owner = roles.Owner;
        Options = new DbContextOptionsBuilder<ReservationDb>().UseNpgsql(owner).Options;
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
