using System.Text.Json;
using System.Text.Json.Serialization;
using Dropline.Infrastructure;
using Npgsql;

internal static partial class AgentIdentity
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Step(string Mandate, Guid Target, Guid RequestId, int Quantity);

    private static async Task<IResult> ToolStep(HttpContext h, string operation, Step body)
    {
        if (operation is not ("permission" or "join" or "reserve" or "checkout" or "order"))
            return Results.NotFound();
        if (body.Quantity != 1 || (operation != "permission" && body.Target == Guid.Empty) ||
            (operation == "reserve" && body.RequestId == Guid.Empty)) return Results.BadRequest();
        if (h.RequestServices.GetService<NpgsqlDataSource>() is null) return FlashSales.Unavailable(h);
        if (await AuthenticateAgent(h) is not string json) return Results.Unauthorized();
        using var agent = JsonDocument.Parse(json);
        if (Verify(body.Mandate) is not Permission p || agent.RootElement.GetProperty("id").GetGuid() != p.agent_id)
            return Results.StatusCode(403);

        async Task<JsonElement> Run(Place? place = null)
        {
            const string sql = """
                SELECT public.agent_step($1,$2,$3,$4,$5,$6,$7,NULLIF($8,uuid_nil_value),$9)::text
                FROM (SELECT '00000000-0000-0000-0000-000000000000'::uuid AS uuid_nil_value) AS args
                """;
            var value = (string)(await Query(h,sql,p.sub,p.agent_id,p.mandate_id,Digest(body.Mandate),
                operation,body.Target,body.RequestId,place?.Pass ?? Guid.Empty,
                DateTimeOffset.FromUnixTimeMilliseconds(place?.Deadline ?? 0)))!;
            return JsonSerializer.Deserialize<JsonElement>(value);
        }

        var result = await Run();
        if (result.TryGetProperty("status",out var state) && state.GetString()=="queue")
        {
            if (h.RequestServices.GetService<WaitingRoom>() is not { } room) return FlashSales.Unavailable(h);
            if (!await room.Allow($"agent:{p.sub:N}",30)) return Results.StatusCode(429);
            var place = await room.Position(body.Target,p.sub,operation=="join");
            if (place.State=="recovering") return FlashSales.Unavailable(h);
            if (operation=="join") return Results.Ok(place.Public);
            result = place.State=="admitted" ? await Run(place) : await Run();
            if (result.GetProperty("status").GetString()=="queue") return Results.Conflict();
            if (place.State=="admitted" && result.TryGetProperty("holdId",out _))
                await room.Consume(body.Target,p.sub,place.Pass);
        }
        return Results.Json(result,statusCode:result.TryGetProperty("status",out var status)
            ? status.GetString() switch
            {
                "missing" => 404, "forbidden" => 403, "conflict" => 422,
                "unavailable" or "budget_exceeded" => 409, "pending" or "processing" => 202,
                _ => 200
            } : 200);
    }
}
