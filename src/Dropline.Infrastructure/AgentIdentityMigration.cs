using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Dropline.Infrastructure;

[DbContext(typeof(ReservationDb))]
[Migration("20261224000400_AgentIdentity")]
public sealed class AgentIdentityMigration : Migration
{
    protected override void Up(MigrationBuilder builder) =>
        builder.Sql(ReservationBaseline.ReadSql("007_agents.sql"));

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Preserve agent registration and revocation history.");
}
