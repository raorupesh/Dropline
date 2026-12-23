using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Dropline.Infrastructure;

// SQL owns the schema. EF tracks versioned installation, not mutable entities.
public sealed class ReservationDb(DbContextOptions<ReservationDb> options) : DbContext(options);

[DbContext(typeof(ReservationDb))]
[Migration("20261222000100_ReservationBaseline")]
public sealed class ReservationBaseline : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var script = ReadSql("001_reservations.sql").Trim();
        if (!script.StartsWith("BEGIN;", StringComparison.Ordinal) ||
            !script.EndsWith("COMMIT;", StringComparison.Ordinal))
            throw new InvalidOperationException("Expected a standalone SQL transaction.");

        // EF owns the outer transaction, including its migration history row.
        migrationBuilder.Sql(script["BEGIN;".Length..^"COMMIT;".Length]);
    }

    internal static string ReadSql(string name)
    {
        using var stream = typeof(ReservationDb).Assembly.GetManifestResourceStream(
            $"Dropline.Infrastructure.Sql.{name}") ?? throw new InvalidOperationException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Use a reviewed corrective migration to preserve reservations.");
}

[DbContext(typeof(ReservationDb))]
[Migration("20261222000200_RestrictedOperations")]
public sealed class RestrictedOperations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(ReservationBaseline.ReadSql("002_restricted_operations.sql"));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Do not restore unrestricted function access.");
}
