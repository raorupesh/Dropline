var builder = DistributedApplication.CreateBuilder(args);

// Supply only the API role, never the cluster administrator.
var reservations = builder.AddConnectionString("reservations");
var queue = builder.AddConnectionString("queue");
var worker = builder.AddConnectionString("worker");
builder.AddProject<Projects.Dropline_Worker>("orders-worker")
    .WithReference(worker)
    .WithReference(queue);
builder.AddProject<Projects.Dropline_Api>("api")
    .WithReference(queue)
    .WithReference(reservations)
    .WithHttpHealthCheck("/health/ready");

using var app = builder.Build();
if (Environment.GetEnvironmentVariable("DROPLINE_PARENT_PIPE") == "1")
{
    await app.StartAsync();
    await Console.In.ReadLineAsync();
    await app.StopAsync();
}
else
{
    app.Run();
}
