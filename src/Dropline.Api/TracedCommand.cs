using System.Diagnostics;
using Npgsql;

internal static class TracedCommand
{
    public static async Task<object?> ExecuteOrderCommand(this NpgsqlCommand command, NpgsqlDataSource db, CancellationToken ct)
    {
        var span = Activity.Current;
        if (span is not { Source.Name: "Dropline.Api", Recorded:true, IdFormat:ActivityIdFormat.W3C })
            return await command.ExecuteScalarAsync(ct);

        // Each batch statement has its own positional parameters. The setting is transaction-local.
        await using var batch = db.CreateBatch();
        var context = new NpgsqlBatchCommand("SELECT set_config('dropline.trace_parent',$1,true)");
        context.Parameters.AddWithValue(span.Id!);
        batch.BatchCommands.Add(context);
        var work = new NpgsqlBatchCommand(command.CommandText);
        foreach (NpgsqlParameter parameter in command.Parameters)
            work.Parameters.Add(parameter.Clone());
        batch.BatchCommands.Add(work);
        await using var reader = await batch.ExecuteReaderAsync(ct);
        if (!await reader.NextResultAsync(ct) || !await reader.ReadAsync(ct)) return null;
        return reader.GetValue(0);
    }
}
