using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Npgsql;
using static CustomerSecurity;

internal static partial class AgentIdentity
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Registration(string Name);

    public static void MapAgents(this WebApplication app)
    {
        var owner = app.MapGroup("/api/v1/me/agents").RequireAuthorization().RequireRateLimiting("agents");
        owner.AddEndpointFilter(VerifyWrite);
        owner.MapPost("", Register);
        owner.MapPost("/{agent:guid}/mandates", Issue);
        var policies = app.MapGroup("/api/v1/me/mandates").RequireAuthorization().RequireRateLimiting("agents");
        policies.AddEndpointFilter(VerifyWrite);
        policies.MapGet("", (Delegate)Policies);
        policies.MapDelete("/{id:guid}", RevokePolicy);
        policies.MapPost("/reviews/{id:guid}", Review);
        app.MapPost("/api/v1/agent/purchases", Purchase).RequireRateLimiting("agents");
        app.MapPost("/api/v1/agent/tools/{operation}", ToolStep).RequireRateLimiting("agents");
        owner.MapGet("", (Delegate)List);
        owner.MapDelete("/{id:guid}", Revoke);
        app.MapGet("/api/v1/agent/me", (Delegate)Identify).RequireRateLimiting("agents");
    }

    private static byte[] Digest(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    private static async Task<object?> Query(HttpContext h, string sql, params object[] values)
    {
        var db = h.RequestServices.GetRequiredService<NpgsqlDataSource>();
        await using var cmd = db.CreateCommand(sql);
        foreach (var value in values) cmd.Parameters.AddWithValue(value);
        return await cmd.ExecuteOrderCommand(db,h.RequestAborted);
    }

    private static async Task<IResult> Register(HttpContext h, Registration body)
    {
        var name = body.Name?.Trim();
        if (name is not { Length: > 0 and <= 60 } || name.Any(char.IsControl)) return Results.BadRequest();
        var key = "dl_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var result = await Query(h, "SELECT public.register_agent($1,$2,$3)",
            Current(h).CustomerId, name, Digest(key));
        return result is Guid id ? Results.Json(new { id, key }, statusCode: 201) : Results.Conflict();
    }

    private static async Task<IResult> List(HttpContext h) =>
        Results.Content((string)(await Query(h, "SELECT public.list_agents($1)::text",
            Current(h).CustomerId))!, "application/json");

    private static async Task<IResult> Revoke(Guid id, HttpContext h) =>
        await Query(h, "SELECT public.revoke_agent($1,$2)", Current(h).CustomerId, id) is true
            ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> Identify(HttpContext h)
    {
        if (h.RequestServices.GetService<NpgsqlDataSource>() is null) return FlashSales.Unavailable(h);
        return await AuthenticateAgent(h) is string json
            ? Results.Content(json, "application/json") : Results.Unauthorized();
    }

    private static async Task<string?> AuthenticateAgent(HttpContext h)
    {
        var auth = h.Request.Headers.Authorization.ToString();
        if (auth.Length == 74 && auth.StartsWith("Bearer dl_", StringComparison.OrdinalIgnoreCase)
            && auth[10..].All(char.IsAsciiHexDigit))
        {
            if (await Query(h, "SELECT public.identify_agent($1)::text", Digest(auth[7..])) is string json)
                return json;
        }
        h.Response.Headers.WWWAuthenticate = "Bearer";
        return null;
    }
}
