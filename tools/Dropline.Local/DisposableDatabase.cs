using Dropline.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Security.Cryptography;

namespace Dropline.Local;

internal static class DisposableDatabase
{
    internal static async Task<(string Owner, string Api, string Worker)> InstallAsync(
        string admin, Guid? apiPassword = null, Guid? workerPassword = null)
    {
        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        async Task<string> CreateLogin(string role)
        {
            // Inputs are fixed role names and a fresh hex password in an isolated test cluster.
            var secret = role switch
            {
                "dropline_api" when apiPassword.HasValue => apiPassword.Value.ToString("N"),
                "dropline_worker" when workerPassword.HasValue => workerPassword.Value.ToString("N"),
                _ => Convert.ToHexString(RandomNumberGenerator.GetBytes(32))
            };
            await using var cmd = new NpgsqlCommand(
                $"CREATE ROLE {role} LOGIN PASSWORD '{secret}'", connection, transaction);
            await cmd.ExecuteNonQueryAsync();
            return new NpgsqlConnectionStringBuilder(admin)
            {
                Username = role, Password = secret, MaxPoolSize = 32, CommandTimeout = 15
            }.ConnectionString;
        }

        var owner = await CreateLogin("dropline_migrator");
        var apiConnection = await CreateLogin("dropline_api");
        var workerConnection = await CreateLogin("dropline_worker");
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

        var options = new DbContextOptionsBuilder<ReservationDb>().UseNpgsql(owner).Options;
        await using var db = new ReservationDb(options);
        await db.Database.MigrateAsync();
        return (owner, apiConnection, workerConnection);
    }
}
