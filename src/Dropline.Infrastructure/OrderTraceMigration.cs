using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Dropline.Infrastructure;

[DbContext(typeof(ReservationDb))]
[Migration("20261225000100_OrderTrace")]
public sealed class OrderTraceMigration : Migration
{
    protected override void Up(MigrationBuilder builder) =>
        builder.Sql(ReservationBaseline.ReadSql("010_order_trace.sql"));

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Preserve order history.");
}
