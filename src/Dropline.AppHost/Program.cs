var builder = DistributedApplication.CreateBuilder(args);

// Supply only the API role, never the cluster administrator.
var reservations = builder.AddConnectionString("reservations");
builder.AddProject<Projects.Dropline_Api>("api")
    .WithReference(reservations)
    .WithHttpHealthCheck("/health/ready");

builder.Build().Run();
