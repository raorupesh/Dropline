using Npgsql;

namespace Dropline.Infrastructure;

public sealed class OrderWorker(NpgsqlDataSource source)
{
    public async Task Payments()
    {
        await using var charge = source.CreateCommand("SELECT public.demo_charge()");
        await charge.ExecuteNonQueryAsync();
        await Drain("SELECT public.settle_next()");
    }

    private async Task Drain(string sql)
    {
        await using var command = source.CreateCommand(sql);
        for (var i = 0; i < 50; i++)
            if (await command.ExecuteScalarAsync() is not true) break;
    }
}
