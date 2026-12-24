using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Dropline.Infrastructure;

[DbContext(typeof(ReservationDb))]
[Migration("20261224000500_Mandates")]
public sealed class MandatesMigration : Migration
{
    protected override void Up(MigrationBuilder builder) =>
        builder.Sql(ReservationBaseline.ReadSql("008_mandates.sql"));

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Preserve delegation and payment history.");
}
