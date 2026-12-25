using System.Net;
using Dropline.Application;
using Dropline.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed partial class ReservationTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    // Exercise the original allocation primitive as owner. The HTTP role cannot invoke it.
    private readonly ReserveItem reserve = new(new PostgresReservations(fixture.Owner));
    private readonly ExpireHold expire = new(new PostgresExpiry(fixture.Worker));

    private async Task<Guid> NewDrop(int units = 10, int seconds = 3600)
    {
        var id = Guid.NewGuid();
        await Scalar("INSERT INTO products(sku,name) VALUES ('demo','Demo') ON CONFLICT DO NOTHING");
        await using var cmd = fixture.Owner.CreateCommand("""
            INSERT INTO drops(id,sku,opens_at,closes_at,price_cents,currency,total)
            VALUES ($1,'demo',now()-interval '1 day',now()+make_interval(secs=>$3),5000,'USD',$2)
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(units);
        cmd.Parameters.AddWithValue(seconds);
        await cmd.ExecuteNonQueryAsync();
        return id;
    }

    private async Task AssertInventory(Guid drop, int held)
    {
        await using var cmd = fixture.Owner.CreateCommand("""
            SELECT held=$2 AND sold=0 AND held=(
              SELECT count(*) FROM reservations WHERE drop_id=$1 AND state='held')
              AND held=(SELECT count(DISTINCT customer_id) FROM reservations
                        WHERE drop_id=$1 AND state='held')
            FROM drops WHERE id=$1
            """);
        cmd.Parameters.AddWithValue(drop);
        cmd.Parameters.AddWithValue(held);
        Assert.Equal(true, await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task MigrationsCanBeAppliedTwice()
    {
        await using var db = new ReservationDb(fixture.Options);
        await db.Database.MigrateAsync();
        Assert.Equal(10, (await db.Database.GetAppliedMigrationsAsync()).Count());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task OneThousandCustomersCompeteForTenUnits()
    {
        var drop = await NewDrop();
        var results = await Task.WhenAll(Enumerable.Range(0, 1000)
            .Select(_ => reserve.ExecuteAsync(drop, Guid.NewGuid())));
        Assert.Equal(10, results.Count(x => x.HasValue));
        await AssertInventory(drop, 10);
    }

    [Fact]
    public async Task ExpirySerializesWithDuplicateClaims()
    {
        for (var round = 0; round < 20; round++)
        {
            var drop = await NewDrop(2);
            var buyer = Guid.NewGuid();
            var original = Assert.IsType<Guid>(await reserve.ExecuteAsync(drop, buyer));
            Assert.False(await expire.ExecuteAsync(original));
            await using var due = fixture.Owner.CreateCommand(
                "UPDATE reservations SET expires_at=now() WHERE id=$1");
            due.Parameters.AddWithValue(original);
            await due.ExecuteNonQueryAsync();

            var claims = Enumerable.Range(0, 16).Select(_ => reserve.ExecuteAsync(drop, buyer)).ToArray();
            var releases = await Task.WhenAll(expire.ExecuteAsync(original), expire.ExecuteAsync(original));
            var winners = (await Task.WhenAll(claims)).Count(x => x.HasValue);
            Assert.Single(releases, released => released);
            Assert.InRange(winners, 0, 1);
            await AssertInventory(drop, winners);
            if (winners == 0) Assert.NotNull(await reserve.ExecuteAsync(drop, buyer));
            await AssertInventory(drop, 1);
        }
    }

    [Fact]
    public async Task ClosingTimeCapsHoldAndClosedDropsReject()
    {
        var closed = await NewDrop(seconds: -1);
        Assert.Null(await reserve.ExecuteAsync(closed, Guid.NewGuid()));
        var drop = await NewDrop(seconds: 30);
        Assert.NotNull(await reserve.ExecuteAsync(drop, Guid.NewGuid()));
        await using var cmd = fixture.Owner.CreateCommand("""
            SELECT expires_at=closes_at FROM reservations r JOIN drops d ON d.id=r.drop_id
            WHERE d.id=$1
            """);
        cmd.Parameters.AddWithValue(drop);
        Assert.Equal(true, await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task AbortedTransactionLeavesNoClaimOrCounter()
    {
        var drop = await NewDrop();
        await using var connection = await fixture.Owner.OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await using var cmd = new NpgsqlCommand("SELECT public.reserve_one($1,$2)", connection, tx);
        cmd.Parameters.AddWithValue(drop);
        cmd.Parameters.AddWithValue(Guid.NewGuid());
        Assert.IsType<Guid>(await cmd.ExecuteScalarAsync());
        await tx.RollbackAsync();
        await AssertInventory(drop, 0);
    }

    [Fact]
    public async Task RuntimeRolesCannotMutateTablesOrInvokeEachOthersFunctions()
    {
        static async Task Denied(NpgsqlDataSource source, string sql)
        {
            await using var cmd = source.CreateCommand(sql);
            var error = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }

        foreach (var source in new[] { fixture.Api, fixture.Worker })
        {
            await Denied(source, "UPDATE public.drops SET held=0 WHERE false");
            await Denied(source, "DELETE FROM public.reservations WHERE false");
            await Denied(source, "SELECT * FROM public.reservations LIMIT 0");
            await Denied(source, "CREATE TABLE public.forbidden(id integer)");
        }
        await Denied(fixture.Api, "SELECT public.expire_one(gen_random_uuid())");
        await Denied(fixture.Api, "SELECT public.reserve_one(gen_random_uuid(), gen_random_uuid())");
        await Denied(fixture.Api, "SELECT public.expire_recorded(gen_random_uuid())");
        await Denied(fixture.Worker, "SELECT public.reserve_one(gen_random_uuid(), gen_random_uuid())");
    }

    [Fact]
    public async Task HealthEndpointsRequireTheRestrictedRoleForReadiness()
    {
        foreach (var (connection, readyExpected) in new[]
                 { ("", false), (fixture.WorkerConnection, false), (fixture.ApiConnection, true) })
        {
            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(
                builder => builder.UseSetting("ConnectionStrings:reservations", connection));
            using var client = app.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
            var ready = await client.GetAsync("/health/ready");
            Assert.Equal(readyExpected ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable,
                ready.StatusCode);
            Assert.Equal(readyExpected ? "Healthy" : "Unhealthy", await ready.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/v1/reservations", null)).StatusCode);
        }
    }
}
