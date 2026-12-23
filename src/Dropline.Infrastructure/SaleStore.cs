using Npgsql;

namespace Dropline.Infrastructure;

public sealed record Sale(Guid Id, string Sku, string Name, string Description, string Category,
    string? ImageUrl, long PriceCents, string Currency, DateTimeOffset OpensAt, DateTimeOffset ClosesAt,
    int Available, bool SoldOut)
{
    public string State => DateTimeOffset.UtcNow >= ClosesAt ? "closed" : SoldOut ? "sold_out" :
        DateTimeOffset.UtcNow < OpensAt ? "upcoming" : Available == 0 ? "allocated" : "open";
}

public sealed class SaleStore(NpgsqlDataSource source)
{
    public async Task<List<Sale>> Catalog(Guid? drop = null, bool worker = false)
    {
        var where = drop.HasValue ? "id=$1" : worker
            ? "closes_at>now() AND opens_at<=now()+interval '5 minutes'" : "closes_at>now()";
        await using var cmd = source.CreateCommand("""
            SELECT id,sku,name,description,category,image_url,price_cents,currency,
                opens_at,closes_at,available,sold_out FROM public.sale_catalog WHERE
            """ + " " + where + " ORDER BY opens_at,id");
        if (drop.HasValue) cmd.Parameters.AddWithValue(drop.Value);
        await using var row = await cmd.ExecuteReaderAsync();
        var list = new List<Sale>();
        while (await row.ReadAsync())
            list.Add(new Sale(row.GetGuid(0),row.GetString(1),row.GetString(2),row.GetString(3),row.GetString(4),
                row.IsDBNull(5) ? null : row.GetString(5), row.GetInt64(6),row.GetString(7),row.GetDateTime(8),
                row.GetDateTime(9),row.GetInt32(10),row.GetBoolean(11)));
        return list;
    }

    private async Task<object?> Call(string sql, params object[] args)
    {
        await using var cmd = source.CreateCommand(sql);
        foreach (var arg in args) cmd.Parameters.AddWithValue(arg);
        return await cmd.ExecuteScalarAsync();
    }

    public async Task<bool> Eligible(Guid customer, Guid drop) =>
        await Call("SELECT public.eligible_for_queue($1,$2)", customer, drop) is true;

    public async Task<string?> Replay(Guid customer, Guid request, string digest) =>
        await Call("SELECT public.sale_replay($1,$2,$3)::text", customer, request, digest) as string;

    public async Task<string> Allocate(Guid customer, Guid drop, Guid request, string digest,
        Guid pass, DateTimeOffset deadline) =>
        (string)(await Call("SELECT public.sale_reserve($1,$2,$3,$4,$5,$6)::text",
            customer, drop, request, digest, pass, deadline))!;

    public async Task<string> Cancel(Guid customer, Guid hold) =>
        (string)(await Call("SELECT public.cancel_hold($1,$2)", customer, hold))!;

    public async Task<List<Guid>> Drift() => await Ids("SELECT id FROM public.inventory_drift");

    private async Task<List<Guid>> Ids(string sql)
    {
        await using var cmd = source.CreateCommand(sql);
        await using var reader = await cmd.ExecuteReaderAsync();
        var ids = new List<Guid>();
        while (await reader.ReadAsync()) ids.Add(reader.GetGuid(0));
        return ids;
    }

    public async Task<int> Sweep(CancellationToken token)
    {
        var ids = await Ids("SELECT id FROM public.due_holds ORDER BY expires_at LIMIT 100");
        var worker = new PostgresExpiry(source);
        var released = 0;
        foreach (var id in ids)
            if (await worker.ExpireAsync(id,token)) released++;
        return released;
    }
}
