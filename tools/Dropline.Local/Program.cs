using Dropline.Local;
using Npgsql;

// Provision only the disposable loopback cluster created by the launcher.
var password = Environment.GetEnvironmentVariable("DROPLINE_LOCAL_ADMIN");
var api = Environment.GetEnvironmentVariable("DROPLINE_LOCAL_API");
if (!Guid.TryParseExact(password, "D", out _) || !Guid.TryParseExact(api, "N", out _) ||
    !Guid.TryParseExact(Environment.GetEnvironmentVariable("DROPLINE_LOCAL_WORKER"), "N", out var worker) ||
    !int.TryParse(Environment.GetEnvironmentVariable("DROPLINE_LOCAL_PORT"), out var port))
    throw new InvalidOperationException("Use the disposable local launcher.");

var roles = await DisposableDatabase.InstallAsync(new NpgsqlConnectionStringBuilder
{
    Host = "127.0.0.1", Port = port, Username = "postgres", Database = "postgres", Password = password
}.ConnectionString, Guid.Parse(api), worker);

await using var owner = NpgsqlDataSource.Create(roles.Owner);
await using var seed = owner.CreateCommand("""
    INSERT INTO products(sku,name,description,category) VALUES
      ('RIDGE-01','Ridge Runner','Lightweight trail shoe','footwear'),
      ('TIDE-02','Tide Low','Low profile everyday shoe','footwear');
    INSERT INTO drops(id,sku,opens_at,closes_at,price_cents,currency,total) VALUES
      (gen_random_uuid(),'RIDGE-01',now()-interval '1 minute',now()+interval '30 minutes',12000,'USD',10),
      (gen_random_uuid(),'TIDE-02',now()+interval '2 minutes',now()+interval '17 minutes',9900,'USD',500);
    """);
await seed.ExecuteNonQueryAsync();
