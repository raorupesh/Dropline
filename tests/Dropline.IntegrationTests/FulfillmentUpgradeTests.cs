using Dropline.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed partial class ReservationTests
{
    [Fact]
    public async Task UpgradeQueuesPaidOrdersOnceAndPreservesPendingPayments()
    {
        static string Upgrade(string connection) =>
            new NpgsqlConnectionStringBuilder(connection) { Database = "dropline_upgrade" }.ConnectionString;

        await using var original = new ReservationDb(fixture.Options);
        var options = new DbContextOptionsBuilder<ReservationDb>()
            .UseNpgsql(Upgrade(original.Database.GetConnectionString()!)).Options;
        await using var db = new ReservationDb(options);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE SCHEMA identity;
            CREATE SCHEMA audit;
            ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
            """);
        await db.Database.MigrateAsync("20261224000200_Checkout");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO identity.users("Id","UserName","NormalizedUserName","Email","NormalizedEmail",
                "EmailConfirmed","SecurityStamp","PhoneNumberConfirmed","TwoFactorEnabled","LockoutEnabled","AccessFailedCount")
            VALUES(gen_random_uuid(),'demo','DEMO','demo@example.test','DEMO@EXAMPLE.TEST',false,
                gen_random_uuid()::text,false,false,false,0);
            INSERT INTO customers(id,user_id,display_name) SELECT gen_random_uuid(),"Id",'Demo' FROM identity.users;
            INSERT INTO products(sku,name) VALUES('demo','Demo');
            INSERT INTO drops(id,sku,opens_at,closes_at,price_cents,currency,total,held,sold)
                SELECT gen_random_uuid(),'demo',now()-interval '1 hour',now()+interval '1 hour',price,'USD',1,
                    (price=300)::int,(price=100)::int FROM (VALUES(100),(200),(300)) t(price);
            INSERT INTO reservations(drop_id,customer_id,price_cents,currency,expires_at,state)
                SELECT d.id,c.id,d.price_cents,d.currency,now()+interval '1 minute',
                    CASE d.price_cents WHEN 100 THEN 'paid' WHEN 200 THEN 'released' ELSE 'paying' END
                FROM drops d CROSS JOIN customers c;
            INSERT INTO orders(customer_id,request_id,reservation_id,method,status)
                SELECT customer_id,gen_random_uuid(),id,
                    CASE state WHEN 'released' THEN 'demo_decline' ELSE 'demo_success' END,
                    CASE state WHEN 'paid' THEN 'paid' WHEN 'released' THEN 'declined' ELSE 'processing' END
                FROM reservations;
            INSERT INTO demo_payments(order_id,captured) SELECT id,status='paid' FROM orders WHERE status<>'processing';
            """);
        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();
        Assert.True(await db.Database.SqlQueryRaw<bool>("""
            SELECT count(*)=1 AND bool_and(o.status='paid') AS "Value"
            FROM paid_outbox e JOIN orders o ON e.order_id=o.id
            """).SingleAsync());

        await using var worker = NpgsqlDataSource.Create(Upgrade(fixture.WorkerConnection));
        var jobs = new OrderWorker(worker);
        await jobs.Payments();
        await jobs.Fulfillment();
        await jobs.Fulfillment();
        Assert.True(await db.Database.SqlQueryRaw<bool>("""
            SELECT count(*)=3 AND count(f.order_id)=2 AND count(e.id)=2
                AND bool_and((o.status='paid')=(f.order_id IS NOT NULL))
                AND bool_and((o.status='paid')=(o.fulfilled_at IS NOT NULL)) AS "Value"
            FROM orders o LEFT JOIN fulfillments f ON f.order_id=o.id
            LEFT JOIN paid_outbox e ON e.order_id=o.id
            """).SingleAsync());
    }
}
