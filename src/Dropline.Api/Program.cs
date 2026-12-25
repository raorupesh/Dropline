using StackExchange.Redis;
using Dropline.Infrastructure;
using Dropline.ServiceDefaults;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("reservations");
builder.Services.AddCustomerSecurity(connection);
if (builder.Configuration.GetConnectionString("queue") is { Length: > 0 } queue)
{
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ => WaitingRoom.Connect(queue));
    builder.Services.AddSingleton<WaitingRoom>();
}
if (!string.IsNullOrWhiteSpace(connection))
{
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connection));
    builder.Services.AddSingleton<SaleStore>();
}
builder.Services.AddHealthChecks().AddCheck<ReservationReadiness>("reservations",
    timeout: TimeSpan.FromSeconds(4));

var app = builder.Build();
using var telemetry = CommerceTelemetry.Start("dropline-api");
app.MapCustomerSecurity();
app.MapSales();
app.MapCheckout();
app.MapStorefront();
app.MapAgents();
app.MapServiceHealth();
app.Run();

internal sealed class ReservationReadiness(IServiceProvider services) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var source = services.GetService<NpgsqlDataSource>();
            if (source is null) return HealthCheckResult.Unhealthy();
            await using var check = source.CreateCommand("""
                SELECT current_user = 'dropline_api'
                  AND has_table_privilege('identity.users', 'SELECT')
                  AND has_function_privilege('public.customer_reservations(uuid,uuid)', 'EXECUTE')
                  AND has_function_privilege('public.sale_reserve(uuid,uuid,uuid,text,uuid,timestamptz)', 'EXECUTE')
                  AND NOT has_function_privilege('public.reserve_one(uuid,uuid)', 'EXECUTE')
                  AND NOT has_function_privilege('public.expire_one(uuid)', 'EXECUTE')
                  AND NOT has_table_privilege('public.drops', 'UPDATE')
                  AND NOT has_table_privilege('public.reservations', 'INSERT')
                """);
            return await check.ExecuteScalarAsync(cancellationToken) is true
                ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
        catch (Exception e) when (e is NpgsqlException or ArgumentException or TimeoutException)
        {
            return HealthCheckResult.Unhealthy();
        }
    }
}

public partial class Program { }
