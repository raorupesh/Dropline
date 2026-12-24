using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dropline.Infrastructure;
using Microsoft.AspNetCore.WebUtilities;
using static CustomerSecurity;

internal static partial class AgentIdentity
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Grant(string Category, string? Sku, long CapCents,
        [property: JsonRequired] long ThresholdCents, int Minutes);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Decision(bool? Approve);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Buy(string Mandate, Guid DropId);

    private sealed record Permission(string iss, string aud, Guid sub, Guid agent_id, Guid mandate_id,
        long exp, string currency, int quantity, Grant policy);

    private static readonly ECDsa SigningKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly string Header = WebEncoders.Base64UrlEncode(
        Encoding.UTF8.GetBytes("""{"alg":"ES256","typ":"JWT"}"""));

    private static string Sign(Permission permission)
    {
        var data = Header + "." + WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(permission));
        lock (SigningKey)
            return data + "." + WebEncoders.Base64UrlEncode(SigningKey.SignData(
                Encoding.ASCII.GetBytes(data), HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    private static Permission? Verify(string token)
    {
        if (token is not { Length: > 0 and <= 4096 }) return null;
        var parts = token.Split('.');
        if (parts.Length != 3 || parts[0] != Header || parts[2].Length != 86) return null;
        try
        {
            var data = Encoding.ASCII.GetBytes(Header + "." + parts[1]);
            lock (SigningKey)
                if (!SigningKey.VerifyData(data, WebEncoders.Base64UrlDecode(parts[2]), HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) return null;
            var p = JsonSerializer.Deserialize<Permission>(WebEncoders.Base64UrlDecode(parts[1]));
            return p is { iss: "dropline", aud: "dropline-checkout", currency: "USD", quantity: 1 }
                && p.exp > DateTimeOffset.UtcNow.ToUnixTimeSeconds() ? p : null;
        }
        catch (Exception e) when (e is FormatException or JsonException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    private static async Task<IResult> Issue(Guid agent, Grant body, HttpContext h)
    {
        var category = body.Category?.Trim();
        var sku = body.Sku?.Trim() ?? "";
        if (category is not { Length: > 0 and <= 80 } || sku.Length > 80 ||
            category.Any(char.IsControl) || sku.Any(char.IsControl) ||
            body.CapCents is < 1 or > 100000000 || body.ThresholdCents < 0 ||
            body.ThresholdCents > body.CapCents || body.Minutes is < 1 or > 60) return Results.BadRequest();
        var buyer = Current(h).CustomerId;
        var id = Guid.NewGuid();
        var expiry = DateTimeOffset.UtcNow.AddMinutes(body.Minutes).ToUnixTimeSeconds();
        var token = Sign(new Permission("dropline","dropline-checkout",buyer,agent,id,expiry,"USD",1,
            body with { Category = category, Sku = sku }));
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiry);
        var issued = await Query(h,"SELECT public.issue_mandate($1,$2,$3,$4,$5,$6,$7,$8,$9)",
            buyer,agent,id,Digest(token),category,sku,body.CapCents,body.ThresholdCents,expiresAt);
        return issued is true ? Results.Json(new { id, mandate = token, expiresAt }, statusCode: 201)
            : Results.NotFound();
    }

    private static async Task<IResult> Policies(HttpContext h) =>
        Results.Content((string)(await Query(h,"SELECT public.owner_mandates($1)::text",
            Current(h).CustomerId))!, "application/json");

    private static async Task<IResult> RevokePolicy(Guid id, HttpContext h) =>
        await Query(h,"SELECT public.revoke_mandate($1,$2)",Current(h).CustomerId,id) is true
            ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> Review(Guid id, Decision body, HttpContext h)
    {
        if (body.Approve is not bool approve) return Results.BadRequest();
        var result = await Query(h,"SELECT public.review_attempt($1,$2,$3)",Current(h).CustomerId,id,approve);
        if (result is "missing") return Results.NotFound();
        return result is string state && state == (approve ? "accepted" : "denied")
            ? Results.Ok(new { status = state }) : Results.Conflict();
    }

    private static async Task<IResult> Purchase(Buy body, HttpContext h)
    {
        if (!Guid.TryParse(h.Request.Headers["Idempotency-Key"],out var key) || key == Guid.Empty ||
            body.DropId == Guid.Empty) return Results.BadRequest();
        if (h.RequestServices.GetService<Npgsql.NpgsqlDataSource>() is null) return FlashSales.Unavailable(h);
        if (await AuthenticateAgent(h) is not string json) return Results.Unauthorized();
        if (Verify(body.Mandate) is not Permission p) return Results.StatusCode(403);
        using var agent = JsonDocument.Parse(json);
        if (agent.RootElement.GetProperty("id").GetGuid() != p.agent_id)
            return Results.StatusCode(403);
        async Task<JsonElement> Attempt(Place? place)
        {
            var value = (string)(await Query(h,
                "SELECT public.delegate_purchase($1,$2,$3,$4,$5,$6,NULLIF($7,'00000000-0000-0000-0000-000000000000'::uuid),$8)::text",
                p.sub,p.agent_id,p.mandate_id,Digest(body.Mandate),body.DropId,key,
                place?.Pass ?? Guid.Empty,DateTimeOffset.FromUnixTimeMilliseconds(place?.Deadline ?? 0)))!;
            return JsonSerializer.Deserialize<JsonElement>(value);
        }

        var result = await Attempt(null);
        if (result.GetProperty("status").GetString() == "queue")
        {
            if (h.RequestServices.GetService<WaitingRoom>() is not { } room) return FlashSales.Unavailable(h);
            if (!await room.Allow($"agent:{p.sub:N}",30)) return Results.StatusCode(429);
            var place = await room.Position(body.DropId,p.sub);
            if (place.State == "rejoin")
            {
                // A concurrent retry may already have committed and consumed the pass.
                result = await Attempt(null);
                if (result.GetProperty("status").GetString() == "queue")
                    place = await room.Position(body.DropId,p.sub,true);
            }
            if (place.State == "recovering") return FlashSales.Unavailable(h);
            if (result.GetProperty("status").GetString() == "queue")
            {
                if (place.State != "admitted") return Results.Json(place.Public,statusCode:202);
                result = await Attempt(place);
                if (result.TryGetProperty("id",out _))
                    await room.Consume(body.DropId,p.sub,place.Pass);
            }
        }
        return Results.Json(result,statusCode:result.GetProperty("status").GetString() switch
        {
            "forbidden" => 403,
            "budget_exceeded" or "unavailable" => 409,
            "key_conflict" => 422,
            "processing" or "pending" => 202,
            _ => 200
        });
    }
}
