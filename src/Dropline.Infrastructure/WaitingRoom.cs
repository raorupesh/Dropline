using StackExchange.Redis;

namespace Dropline.Infrastructure;

public sealed record Place(string State, long? Position = null, Guid Generation = default,
    Guid Pass = default, long Deadline = 0)
{
    public object Public => new { State, Position, expiresAt = Deadline == 0 ? (DateTimeOffset?)null :
        DateTimeOffset.FromUnixTimeMilliseconds(Deadline) };
}

public sealed class WaitingRoom(IConnectionMultiplexer redis)
{
    private readonly IDatabase cache = redis.GetDatabase();
    private static readonly string Script = Load();

    public static ConnectionMultiplexer Connect(string connection)
    {
        var config = ConfigurationOptions.Parse(connection);
        config.AbortOnConnectFail = false;
        config.BacklogPolicy = BacklogPolicy.FailFast;
        config.ConnectRetry = 1;
        config.IncludeDetailInExceptions = false;
        return ConnectionMultiplexer.Connect(config);
    }

    private static string Load()
    {
        using var reader = new StreamReader(typeof(WaitingRoom).Assembly.GetManifestResourceStream(
            "Dropline.Infrastructure.Queue.waiting.lua")!);
        return reader.ReadToEnd();
    }

    private static RedisKey[] Keys(Guid drop)
    {
        var prefix = $"drop:{{{drop:N}}}:";
        return [prefix+"meta", prefix+"queue", prefix+"live", prefix+"passes"];
    }

    public async Task<int> Tick(Sale sale, int batch = 50)
    {
        RedisValue[] args = ["tick", Guid.NewGuid().ToString("N"), sale.OpensAt.ToUnixTimeMilliseconds(),
            sale.ClosesAt.ToUnixTimeMilliseconds(), sale.Available,
            .. Enumerable.Range(0, Math.Clamp(batch, 1, 50)).Select(_ => (RedisValue)Guid.NewGuid().ToString("N"))];
        return (int)await cache.ScriptEvaluateAsync(Script, Keys(sale.Id), args);
    }

    public async Task<Place> Position(Guid drop, Guid customer, bool join = false)
    {
        var row = (RedisResult[])(await cache.ScriptEvaluateAsync(Script, Keys(drop),
            [join ? "join" : "status", customer.ToString("N")]))!;
        var state = row[0].ToString();
        return state switch
        {
            "admitted" => new Place(state, null, Guid.Parse(row[1].ToString()), Guid.Parse(row[2].ToString()), (long)row[3]),
            "waiting" => new Place(state, (long)row[1]),
            _ => new Place(state)
        };
    }

    public Task Consume(Guid drop, Guid customer, Guid pass) =>
        cache.ScriptEvaluateAsync(Script, Keys(drop), ["consume",customer.ToString("N"),pass.ToString("N")]);

    public async Task<bool> Allow(string partition, int limit) =>
        (long)await cache.ScriptEvaluateAsync("""
            local n = redis.call('INCR',KEYS[1])
            if n==1 then redis.call('EXPIRE',KEYS[1],60) end
            return n
            """, ["sale-limit:"+partition]) <= limit;

    // Retries of an admitted operation share the same customer quota slot.
    public async Task<bool> AllowReservation(Guid customer, Guid request) =>
        (long)await cache.ScriptEvaluateAsync("""
            if redis.call('SISMEMBER',KEYS[1],ARGV[1])==1 then return 1 end
            if redis.call('SCARD',KEYS[1])>=10 then return 0 end
            redis.call('SADD',KEYS[1],ARGV[1])
            if redis.call('SCARD',KEYS[1])==1 then redis.call('EXPIRE',KEYS[1],60) end
            return 1
            """, [$"sale-reserve:{customer:N}"], [request.ToString("N")]) == 1;

    // A bounded stream lasts less than its lease. A dead instance cannot hold slots forever.
    public async Task<bool> StreamLease(Guid customer, Guid lease, bool release = false) =>
        (long)await cache.ScriptEvaluateAsync("""
            if ARGV[2]=='release' then return redis.call('ZREM',KEYS[1],ARGV[1]) end
            local now=tonumber(redis.call('TIME')[1])
            redis.call('ZREMRANGEBYSCORE',KEYS[1],'-inf',now)
            if redis.call('ZCARD',KEYS[1])>=2 then return 0 end
            redis.call('ZADD',KEYS[1],now+40,ARGV[1])
            redis.call('EXPIRE',KEYS[1],45)
            return 1
            """, [$"sale-stream:{customer:N}"], [lease.ToString("N"),release ? "release" : "open"]) == 1;
}
