using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Dropline.Infrastructure;

[DbContext(typeof(ReservationDb))]
[Migration("20261224000200_Checkout")]
public sealed class CheckoutMigration : Migration
{
    protected override void Up(MigrationBuilder builder) =>
        builder.Sql(ReservationBaseline.ReadSql("005_checkout.sql"));

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Preserve order and payment history.");
}
