using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Dropline.Infrastructure;

[DbContext(typeof(ReservationDb))]
[Migration("20261223000100_Identity")]
public sealed class CustomerIdentity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(ReservationBaseline.ReadSql("003_identity.sql"));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Preserve customer accounts and audit history.");
}

// The minimal user store uses password and lockout fields only.
// Roles, external login and persistent token stores are outside this milestone.
public sealed class Accounts(DbContextOptions<Accounts> options)
    : IdentityUserContext<IdentityUser<Guid>, Guid>(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<IdentityUser<Guid>>().ToTable("users", "identity");
    }
}
