using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Dropline.Infrastructure;

[DbContext(typeof(ReservationDb))]
[Migration("20261224000300_Fulfillment")]
public sealed class FulfillmentMigration : Migration
{
    protected override void Up(MigrationBuilder builder) =>
        builder.Sql(ReservationBaseline.ReadSql("006_fulfillment.sql"));

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Preserve order and payment history.");
}
