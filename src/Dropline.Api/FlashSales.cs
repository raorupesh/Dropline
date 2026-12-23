using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dropline.Application;
using Dropline.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using static CustomerSecurity;

internal static class FlashSales
{
    private sealed record Admission(Guid Customer, Guid Drop, Guid Generation, Guid Pass, long Deadline);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Request(string AdmissionToken);

    public static void MapSales(this WebApplication app)
    {
        var catalog = app.MapGroup("/api/v1/drops");
        catalog.MapGet("", async (HttpContext h) => Store(h) is { } db
            ? Results.Ok(await db.Catalog()) : Unavailable(h));
        catalog.MapGet("/{id:guid}", async (Guid id, HttpContext h) =>
        {
            if (Store(h) is not { } db) return Unavailable(h);
            var sale = (await db.Catalog(id)).SingleOrDefault();
            return sale is null ? Results.NotFound() : Results.Ok(sale);
        });

        var drop = catalog.MapGroup("/{id:guid}").RequireAuthorization();
        drop.AddEndpointFilter(VerifyWrite);
        drop.MapPost("/queue/join", (Guid id, HttpContext h) => Queue(id,h,"join"));
        drop.MapGet("/queue", (Guid id, HttpContext h) => Queue(id,h,"status"));
        drop.MapPost("/admission", (Guid id, HttpContext h) => Queue(id,h,"admission"));
        drop.MapGet("/queue/stream", Stream);
        drop.MapPost("/reservations", Reserve);
        app.MapDelete("/api/v1/me/reservations/{id:guid}", Cancel)
            .RequireAuthorization().RequireRateLimiting("cancel").AddEndpointFilter(VerifyWrite);
    }

    private static SaleStore? Store(HttpContext h) => h.RequestServices.GetService<SaleStore>();
    private static WaitingRoom? Room(HttpContext h) => h.RequestServices.GetService<WaitingRoom>();
    private static IDataProtector Protector(HttpContext h) =>
        h.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("Dropline.Admission.v1");

    internal static IResult Unavailable(HttpContext h)
    {
        h.Response.Headers.RetryAfter = "3";
        return Results.Problem(statusCode: 503, title: "Temporarily unavailable");
    }

    private static IResult Error(int code, string reason) => Results.Problem(statusCode: code,
        title: reason, extensions: new Dictionary<string, object?> { ["reasonCode"] = reason });

    private static string Digest(string input) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    private static async Task<bool> Allowed(HttpContext h, WaitingRoom room, string action, int count)
    {
        var ip = Digest(h.Connection.RemoteIpAddress?.ToString() ?? "loopback");
        return await room.Allow($"{action}:ip:{ip}", count * 20)
            && await room.Allow($"{action}:customer:{Current(h).CustomerId:N}",count);
    }

    private static async Task<IResult> Queue(Guid id, HttpContext h, string action)
    {
        if (Store(h) is not { } db || Room(h) is not { } room) return Unavailable(h);
        var customer = Current(h).CustomerId;
        if (!await Allowed(h,room,action,action == "join" ? 5 : 30)) return Error(429,"rate_limited");
        var sale = (await db.Catalog(id)).SingleOrDefault();
        if (sale is null) return Results.NotFound();
        if (sale.State is "sold_out" or "closed") return Error(409,sale.State);
        if (sale.OpensAt > DateTimeOffset.UtcNow.AddMinutes(5)) return Error(409,"too_early");
        if (action == "join" && !await db.Eligible(customer,id)) return Error(409,"already_claimed");
        var place = await room.Position(id, customer, action == "join");
        if (place.State == "recovering") return Unavailable(h);
        if (action != "admission") return Results.Ok(place.Public);
        if (place.State != "admitted") return Error(403,"not_admitted");
        var grant = new Admission(customer,id,place.Generation,place.Pass,place.Deadline);
        return Results.Ok(new { admissionToken = Protector(h).Protect(JsonSerializer.Serialize(grant)),
            expiresAt = DateTimeOffset.FromUnixTimeMilliseconds(place.Deadline) });
    }

    private static IResult Decision(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var outcome = doc.RootElement.GetProperty("outcome").GetString()!;
        return outcome switch
        {
            "held" => Results.Content(json, "application/json", statusCode: 201),
            "key_conflict" => Error(422,outcome),
            "denied" or "expired" or "used" => Error(403,outcome),
            "missing" => Results.NotFound(),
            _ => Error(409,outcome)
        };
    }

    private static async Task<IResult> Reserve(Guid id, Request body, HttpContext h)
    {
        if (!Guid.TryParse(h.Request.Headers["Idempotency-Key"],out var request) || request == Guid.Empty ||
            body.AdmissionToken is not { Length: > 0 and <= 2048 }) return Error(400,"invalid_request");
        if (Store(h) is not { } db) return Unavailable(h);
        var customer = Current(h).CustomerId;
        var digest = Digest($"{id:N}:{body.AdmissionToken}");
        if (await db.Replay(customer,request,digest) is { } replay) return Decision(replay);
        if (Room(h) is not { } room) return Unavailable(h);
        var ip = Digest(h.Connection.RemoteIpAddress?.ToString() ?? "loopback");
        if (!await room.Allow("reserve:ip:"+ip,200) || !await room.AllowReservation(customer,request))
            return Error(429,"rate_limited");
        Admission? grant;
        try { grant = JsonSerializer.Deserialize<Admission>(Protector(h).Unprotect(body.AdmissionToken)); }
        catch (CryptographicException) { return Error(403,"invalid_admission"); }
        if (grant is null || grant.Customer != customer || grant.Drop != id)
            return Error(403,"invalid_admission");

        var place = await room.Position(id, customer);
        if (place.State == "recovering") return Unavailable(h);
        if (place.State != "admitted" || place.Pass != grant.Pass ||
            place.Generation != grant.Generation || grant.Deadline != place.Deadline)
        {
            // A concurrent request can commit and consume between lookup and verification.
            return await db.Replay(customer,request,digest) is { } completed
                ? Decision(completed) : Error(403,"invalid_admission");
        }
        var result = await db.Allocate(customer,id,request,digest,grant.Pass,
            DateTimeOffset.FromUnixTimeMilliseconds(grant.Deadline));
        var decision = Decision(result);
        if (decision is IStatusCodeHttpResult { StatusCode: 422 }) return decision;
        try { await room.Consume(id,customer,grant.Pass); }
        catch (Exception e) when (e is RedisException or RedisTimeoutException)
        {
            // The database has already consumed the pass. Redis will age it out.
        }
        return decision;
    }

    private static async Task<IResult> Cancel(Guid id, HttpContext h)
    {
        if (Store(h) is not { } db) return Unavailable(h);
        try
        {
            if (Room(h) is { } room && !await Allowed(h,room,"cancel",10)) return Error(429,"rate_limited");
        }
        catch (Exception e) when (e is RedisException or RedisTimeoutException)
        {
            // The process-local IP limiter remains active during a cache outage.
        }
        return await db.Cancel(Current(h).CustomerId,id) switch
        {
            "missing" => Results.NotFound(),
            "released" => Results.NoContent(),
            _ => Error(409,"cannot_cancel")
        };
    }

    private static async Task<bool> Active(Accounts db, CustomerContext customer) =>
        await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM identity.sessions s
            JOIN identity.users u ON s.user_id=u."Id"
            JOIN public.customers c ON c.user_id=s.user_id
            WHERE s.id={customer.SessionId} AND c.id={customer.CustomerId} AND c.active
            AND s.stamp=u."SecurityStamp" AND s.revoked_at IS NULL
            AND s.last_seen>now()-interval '30 minutes' AND s.issued_at>now()-interval '8 hours') AS "Value"
            """).SingleAsync();

    private static async Task<IResult> Stream(Guid id, HttpContext h, Accounts db)
    {
        if (Room(h) is not { } room || Store(h) is not { } store) return Unavailable(h);
        var caller = Current(h);
        if (!await Allowed(h,room,"stream",30)) return Error(429,"rate_limited");
        if ((await store.Catalog(id)).Count == 0) return Results.NotFound();
        var lease = Guid.NewGuid();
        if (!await room.StreamLease(caller.CustomerId,lease)) return Error(429,"stream_limit");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(h.RequestAborted);
        lifetime.CancelAfter(TimeSpan.FromSeconds(30));
        var token = lifetime.Token;
        try
        {
            h.Response.ContentType = "text/event-stream";
            while (!token.IsCancellationRequested && await Active(db,caller))
            {
                var place = await room.Position(id,caller.CustomerId);
                var name = place.State == "admitted" ? "admission" : "queue-update";
                var data = JsonSerializer.Serialize(place.Public, JsonSerializerOptions.Web);
                await h.Response.WriteAsync($"event: {name}\ndata: {data}\n\n",token);
                await h.Response.Body.FlushAsync(token);
                if (place.State != "waiting") break;
                await Task.Delay(2000,token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (h.Response.HasStarted && ex is RedisException or TimeoutException or Npgsql.NpgsqlException)
        {
            // End the stream. The client reconnects through normal authentication.
        }
        finally
        {
            try { await room.StreamLease(caller.CustomerId,lease,true); }
            catch (Exception e) when (e is RedisException or RedisTimeoutException) { }
        }
        return Results.Empty;
    }
}
