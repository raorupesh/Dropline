using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed partial class ReservationTests
{
    private const string Auth = "/api/v1/auth/";
    private const string Me = "/api/v1/me";
    private static string NewEmail() => $"{Guid.NewGuid():N}@example.test";
    private static string NewPassword() => $"synthetic-{Guid.NewGuid():N}";

    private WebApplicationFactory<Program> Site() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:reservations", fixture.ApiConnection));

    private static HttpClient Browser(WebApplicationFactory<Program> site) =>
        site.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });

    private static async Task<HttpResponseMessage> Write(HttpClient client, string path, object? data = null)
    {
        var token = await client.GetFromJsonAsync<JsonElement>(Auth + "csrf");
        using var request = new HttpRequestMessage(data is null ? HttpMethod.Delete : HttpMethod.Post, path);
        request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
        if (data is not null) request.Content = JsonContent.Create(data);
        return await client.SendAsync(request);
    }

    private static async Task Register(HttpClient client, string email, string password)
    {
        var response = await Write(client, Auth + "register", new { email, password, displayName = "Shopper" });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    private static async Task<string> SignIn(HttpClient client, string email, string password)
    {
        var login = await Write(client, Auth + "login", new { email, password });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var cookie = login.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Host-dropline.auth="));
        foreach (var attribute in new[] { "secure", "httponly", "samesite=lax", "path=/" })
            Assert.True(cookie.Contains(attribute, StringComparison.OrdinalIgnoreCase));
        return cookie.Split(';')[0];
    }

    private static async Task<Guid> CreateShopper(HttpClient client)
    {
        var email = NewEmail();
        var password = NewPassword();
        await Register(client, email, password);
        await SignIn(client, email, password);
        return (await client.GetFromJsonAsync<JsonElement>(Me)).GetProperty("customerId").GetGuid();
    }

    private async Task<object?> Scalar(string sql, params object[] args)
    {
        await using var command = fixture.Owner.CreateCommand(sql);
        foreach (var value in args) command.Parameters.AddWithValue(value);
        return await command.ExecuteScalarAsync();
    }

    [Fact]
    public async Task AntiForgeryAndLogoutReplay()
    {
        using var site = Site();
        using var client = Browser(site);
        using var insecure = site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.BadRequest, (await insecure.GetAsync(Auth + "csrf")).StatusCode);
        var email = NewEmail();
        var password = NewPassword();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Me)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(Auth + "login", new { email, password })).StatusCode);
        await Register(client, email, password);
        var cookie = await SignIn(client, email, password);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Auth + "logout", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Me)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(client, Auth + "logout", new { })).StatusCode);
        using var replay = Browser(site);
        replay.DefaultRequestHeaders.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync(Me)).StatusCode);
    }

    [Fact]
    public async Task ForeignReservationsAndSessionsAreInvisible()
    {
        using var site = Site();
        using var a = Browser(site);
        using var b = Browser(site);
        var owner = await CreateShopper(a);
        await CreateShopper(b);
        var hold = Assert.IsType<Guid>(await reserve.ExecuteAsync(await NewDrop(), owner));
        var path = Me + "/reservations/";
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync(path + hold)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(path + hold)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(path + Guid.NewGuid())).StatusCode);
        Assert.Empty(await b.GetFromJsonAsync<JsonElement[]>(Me + "/reservations") ?? throw new InvalidOperationException());
        var sessions = await a.GetFromJsonAsync<JsonElement[]>(Me + "/sessions");
        var id = Assert.Single(sessions!).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await Write(b, Me + "/sessions/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync(Me)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(a, Me + "/sessions/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetAsync(Me)).StatusCode);
    }

    [Fact]
    public async Task ConcurrentAndRepeatedRegistrationCreateOneProfile()
    {
        using var site = Site();
        using var a = Browser(site);
        using var b = Browser(site);
        var email = NewEmail();
        var password = NewPassword();
        await Task.WhenAll(Register(a, email, password), Register(b, email, password));
        await Register(a, email.ToUpperInvariant(), password);
        Assert.Equal(1L, await Scalar("""
            SELECT count(*) FROM identity.users u JOIN customers c ON u."Id"=c.user_id
            WHERE u."Email"=$1
            """, email));
    }

    [Fact]
    public async Task ProfileFailureRollsBackIdentity()
    {
        using var site = Site();
        using var client = Browser(site);
        var email = NewEmail();
        await Scalar("ALTER TABLE customers ADD CONSTRAINT test_reject CHECK(display_name <> 'RejectFixture')");
        try
        {
            var response = await Write(client, Auth + "register",
                new { email, password = NewPassword(), displayName = "RejectFixture" });
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(0L, await Scalar("SELECT count(*) FROM identity.users WHERE \"Email\"=$1", email));
        }
        finally { await Scalar("ALTER TABLE customers DROP CONSTRAINT test_reject"); }
    }

    [Theory]
    [InlineData("idle")]
    [InlineData("absolute")]
    [InlineData("disabled")]
    public async Task InvalidSessionsAreRejected(string reason)
    {
        using var site = Site();
        using var client = Browser(site);
        var customer = await CreateShopper(client);
        var sql = reason switch
        {
            "idle" => "UPDATE identity.sessions SET last_seen=now()-interval '31 minutes' WHERE user_id=(SELECT user_id FROM customers WHERE id=$1)",
            "absolute" => "UPDATE identity.sessions SET issued_at=now()-interval '9 hours' WHERE user_id=(SELECT user_id FROM customers WHERE id=$1)",
            _ => "UPDATE customers SET active=false WHERE id=$1"
        };
        await Scalar(sql, customer);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Me)).StatusCode);
    }

    [Fact]
    public async Task LockoutAndIpThrottlingAreEnforced()
    {
        using var site = Site();
        using var client = Browser(site);
        var email = NewEmail();
        var password = NewPassword();
        await Register(client, email, password);
        for (int i = 0; i < 10; i++)
        {
            var response = await Write(client, Auth + "login",
                new { email, password = i < 5 ? NewPassword() : password });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await Write(client, Auth + "login", new { email, password })).StatusCode);
        Assert.Equal(1L, await Scalar("""
            SELECT count(*) FROM audit.security_events e JOIN identity.users u ON u."Id"=e.user_id
            WHERE u."Email"=$1 AND event='account.locked'
            """, email));
    }

    [Fact]
    public async Task SessionStoreFailureDeniesAccess()
    {
        using var site = Site();
        using var client = Browser(site);
        await CreateShopper(client);
        await Scalar("REVOKE SELECT ON identity.sessions FROM dropline_api");
        try { Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(Me)).StatusCode); }
        finally { await Scalar("GRANT SELECT ON identity.sessions TO dropline_api"); }
    }
}
