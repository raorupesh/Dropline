using Npgsql;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Dropline.Infrastructure;

public sealed class OrderWorker(NpgsqlDataSource source)
{
    private static readonly ActivitySource Traces = new("Dropline.Orders");
    private static readonly Meter Metrics = new("Dropline.Orders");
    private static readonly Counter<long> Completed = Metrics.CreateCounter<long>("dropline.worker.processed");
    public async Task Payments()
    {
        await using var charge = source.CreateCommand("SELECT public.demo_charge()");
        await charge.ExecuteNonQueryAsync();
        await Drain("public.settle_next()", "payment.settle");
    }

    public async Task Fulfillment()
    {
        await using var relay = source.CreateCommand("SELECT public.relay_paid()");
        await relay.ExecuteNonQueryAsync();
        await Drain("public.fulfill_next()", "delivery.consume");
    }

    private async Task Drain(string function, string operation)
    {
        // The worker learns which order it handled only after SKIP LOCKED selects it.
        await using var command = source.CreateCommand($"""
            WITH job AS MATERIALIZED (SELECT {function} AS done)
            SELECT coalesce(current_setting('dropline.completed_parent',true),'') FROM job WHERE done
            """);
        for (var i = 0; i < 50; i++)
        {
            var start = DateTimeOffset.UtcNow;
            if (await command.ExecuteScalarAsync() is not string parent) break;
            Completed.Add(1,new KeyValuePair<string,object?>("operation",operation));
            ActivityContext.TryParse(parent,null,true,out var context);
            using var span = Traces.StartActivity(operation,ActivityKind.Consumer,context,startTime:start);
        }
    }
}
