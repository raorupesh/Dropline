using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace Dropline.ServiceDefaults;

public static class HealthEndpoints
{
    public static void MapServiceHealth(this WebApplication app)
    {
        // The default writer returns only the aggregate status.
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready");
    }
}
