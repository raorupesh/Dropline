using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Dropline.ServiceDefaults;

public sealed class CommerceTelemetry : IDisposable
{
    private static readonly ActivitySource Source = new("Dropline.Api");
    private static readonly Meter Meter = new("Dropline.Api");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("dropline.request.duration","ms");
    private readonly TracerProvider traces;
    private readonly MeterProvider metrics;

    private CommerceTelemetry(string name)
    {
        var resource = ResourceBuilder.CreateEmpty().AddService(name, autoGenerateServiceInstanceId:false);
        traces = Sdk.CreateTracerProviderBuilder().SetResourceBuilder(resource)
            .AddSource("Dropline.Api","Dropline.Orders").AddOtlpExporter().Build();
        metrics = Sdk.CreateMeterProviderBuilder().SetResourceBuilder(resource)
            .AddMeter("Dropline.Api","Dropline.Orders").AddOtlpExporter().Build();
    }

    public static CommerceTelemetry? Start(string service)
    {
        var endpoint = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
        if (string.IsNullOrWhiteSpace(endpoint)) return null;
        foreach (var key in new[]{"OTEL_EXPORTER_OTLP_ENDPOINT","OTEL_EXPORTER_OTLP_TRACES_ENDPOINT","OTEL_EXPORTER_OTLP_METRICS_ENDPOINT"})
        {
            var value = Environment.GetEnvironmentVariable(key);
            if (!string.IsNullOrEmpty(value) && (!Uri.TryCreate(value,UriKind.Absolute,out var url)
                || !url.IsLoopback || url.Scheme is not ("https" or "http") || url.UserInfo.Length!=0))
                throw new InvalidOperationException("The demo only supports loopback OTLP endpoints.");
        }
        return new CommerceTelemetry(service);
    }

    public static async Task ObserveRequest(HttpContext http, RequestDelegate next)
    {
        if (!Source.HasListeners() || http.GetEndpoint() is not RouteEndpoint route ||
            route.RoutePattern.RawText is not string path || !path.StartsWith("/api/",StringComparison.Ordinal))
        {
            await next(http);
            return;
        }
        var start = Stopwatch.GetTimestamp();
        using var span = Source.StartActivity(path,ActivityKind.Server);
        var status = 500;
        try
        {
            await next(http);
            status = http.Response.StatusCode;
        }
        finally
        {
            span?.SetTag("http.response.status_code",status);
            if (status>=500) span?.SetStatus(ActivityStatusCode.Error);
            Duration.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                new KeyValuePair<string,object?>("http.route",path),
                new KeyValuePair<string,object?>("status.class",status/100));
        }
    }

    public void Dispose()
    {
        metrics.Dispose();
        traces.Dispose();
    }
}
