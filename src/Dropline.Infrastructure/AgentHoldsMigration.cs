using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Dropline.Infrastructure;

[DbContext(typeof(ReservationDb))]
[Migration("20261224000600_AgentHolds")]
public sealed class AgentHoldsMigration : Migration
{
    protected override void Up(MigrationBuilder builder) =>
        builder.Sql(ReservationBaseline.ReadSql("009_agent_holds.sql"));

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Preserve order and payment history.");
}
