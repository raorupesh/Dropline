using Dropline.Application;
using Npgsql;

namespace Dropline.Infrastructure;

public sealed class PostgresReservations(NpgsqlDataSource source) : IReservationStore
{
    public async Task<Guid?> ReserveAsync(Guid dropId, Guid customerId, CancellationToken cancellation)
    {
        await using var command = source.CreateCommand("SELECT public.reserve_one($1,$2)");
        command.Parameters.AddWithValue(dropId);
        command.Parameters.AddWithValue(customerId);
        var value = await command.ExecuteScalarAsync(cancellation);
        return value is DBNull ? null : (Guid?)value;
    }
}

public sealed class PostgresExpiry(NpgsqlDataSource source) : IExpiryStore
{
    public async Task<bool> ExpireAsync(Guid reservationId, CancellationToken cancellation)
    {
        await using var command = source.CreateCommand("SELECT public.expire_recorded($1)");
        command.Parameters.AddWithValue(reservationId);
        return await command.ExecuteScalarAsync(cancellation) is true;
    }
}
