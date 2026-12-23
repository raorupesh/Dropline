using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Dropline.Infrastructure;

[DbContext(typeof(ReservationDb))]
[Migration("20261224000100_FlashSales")]
public sealed class FlashSalesMigration : Migration
{
    protected override void Up(MigrationBuilder builder) =>
        builder.Sql(ReservationBaseline.ReadSql("004_flash_sales.sql"));

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Preserve inventory, admissions and reservation history.");
}
