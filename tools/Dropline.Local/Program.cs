using Dropline.Local;
using Npgsql;

// Provision only the disposable loopback cluster created by the launcher.
var password = Environment.GetEnvironmentVariable("DROPLINE_LOCAL_ADMIN");
var api = Environment.GetEnvironmentVariable("DROPLINE_LOCAL_API");
if (!Guid.TryParseExact(password, "D", out _) || !Guid.TryParseExact(api, "N", out _) ||
    !int.TryParse(Environment.GetEnvironmentVariable("DROPLINE_LOCAL_PORT"), out var port))
    throw new InvalidOperationException("Use the disposable local launcher.");

await DisposableDatabase.InstallAsync(new NpgsqlConnectionStringBuilder
{
    Host = "127.0.0.1", Port = port, Username = "postgres", Database = "postgres", Password = password
}.ConnectionString, Guid.Parse(api));
