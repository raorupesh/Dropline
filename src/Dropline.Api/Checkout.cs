using System.Text.Json.Serialization;
using Npgsql;
using static CustomerSecurity;

internal static class Checkout
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Request(Guid ReservationId, string PaymentMethod);

    public static void MapCheckout(this WebApplication app)
    {
        var routes = app.MapGroup("/api/v1").RequireAuthorization();
        routes.AddEndpointFilter(VerifyWrite);
        routes.MapPost("/checkout", Start);
        routes.MapGet("/me/orders/{id:guid}", Read);
    }

    private static async Task<IResult> Start(HttpContext h, Request body)
    {
        if (!Guid.TryParse(h.Request.Headers["Idempotency-Key"],out var key) || key == Guid.Empty ||
            body.ReservationId == Guid.Empty || body.PaymentMethod is not ("demo_success" or "demo_decline"))
            return Results.BadRequest();
        if (h.RequestServices.GetService<NpgsqlDataSource>() is not { } db) return FlashSales.Unavailable(h);
        await using var cmd = db.CreateCommand("SELECT public.start_checkout($1,$2,$3,$4)");
        cmd.Parameters.AddWithValue(Current(h).CustomerId);
        cmd.Parameters.AddWithValue(key);
        cmd.Parameters.AddWithValue(body.ReservationId);
        cmd.Parameters.AddWithValue(body.PaymentMethod);
        return await cmd.ExecuteOrderCommand(db,h.RequestAborted) switch
        {
            "missing" => Results.NotFound(),
            "conflict" => Results.UnprocessableEntity(),
            "unavailable" => Results.Conflict(),
            string id => Results.Accepted($"/api/v1/me/orders/{id}",new { id }),
            _ => FlashSales.Unavailable(h)
        };
    }

    private static async Task<IResult> Read(Guid id, HttpContext h)
    {
        if (h.RequestServices.GetService<NpgsqlDataSource>() is not { } db) return FlashSales.Unavailable(h);
        await using var cmd = db.CreateCommand("SELECT public.own_order($1,$2)::text");
        cmd.Parameters.AddWithValue(Current(h).CustomerId);
        cmd.Parameters.AddWithValue(id);
        return await cmd.ExecuteScalarAsync() is string json
            ? Results.Content(json,"application/json") : Results.NotFound();
    }
}
