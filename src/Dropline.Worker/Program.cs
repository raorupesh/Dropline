using Dropline.Infrastructure;
using Npgsql;
using StackExchange.Redis;

using var telemetry = Dropline.ServiceDefaults.CommerceTelemetry.Start("dropline-worker");

var worker = Environment.GetEnvironmentVariable("ConnectionStrings__worker")
    ?? throw new InvalidOperationException("Worker connection required.");
var redis = Environment.GetEnvironmentVariable("ConnectionStrings__queue")
    ?? throw new InvalidOperationException("Queue connection required.");
await using var source = NpgsqlDataSource.Create(worker);
using var stopping = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopping.Cancel(); };
var store = new SaleStore(source);
var token = stopping.Token;

async Task Repeat(string name, int seconds, Func<Task> job)
{
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
    do
    {
        try { await job(); }
        catch (Exception e) when (e is RedisException or NpgsqlException or TimeoutException)
        {
            Console.Error.WriteLine($"{name} unavailable ({e.GetType().Name}), retrying");
        }
    } while (await timer.WaitForNextTickAsync(token));
}

// Start expiry before connecting to Redis. An outage must not strand stock.
var orders = new OrderWorker(source);
var payments = Repeat("payments", 1, orders.Payments);
var fulfillment = Repeat("fulfillment", 1, orders.Fulfillment);
var reviews = Repeat("approval expiry", 1, async () =>
{
    await using var command = source.CreateCommand("SELECT public.timeout_review()");
    for (var i = 0; i < 50; i++)
        if (await command.ExecuteScalarAsync(token) is not true) break;
});
var sweep = Repeat("expiry", 1, async () => { await store.Sweep(token); });
var reconcile = Repeat("reconciliation", 30, async () =>
{
    foreach (var id in await store.Drift()) Console.Error.WriteLine($"Inventory mismatch on drop {id}");
});
using var client = WaitingRoom.Connect(redis);
var room = new WaitingRoom(client);
var admit = Repeat("admission", 1, async () =>
{
    foreach (var sale in await store.Catalog(worker: true)) await room.Tick(sale);
});
try { await Task.WhenAll(sweep, reconcile, admit, payments, fulfillment, reviews); }
catch (OperationCanceledException) when (token.IsCancellationRequested) { }
