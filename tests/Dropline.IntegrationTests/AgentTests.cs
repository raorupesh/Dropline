using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed partial class ReservationTests
{
    [Fact]
    public async Task AgentKeyIsShownOnceBoundToAgentAndRevocable()
    {
        using var site = Site();
        using var owner = Browser(site);
        using var other = Browser(site);
        using var agent = Browser(site);
        await CreateShopper(owner);
        await CreateShopper(other);
        const string path = "/api/v1/me/agents";
        const string identity = "/api/v1/agent/me";
        var body = new { name = "Scout" };
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.PostAsJsonAsync(path,body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Write(owner,path,new { name = " ", ownerId = Guid.NewGuid() })).StatusCode);
        var response = await Write(owner,path,body);
        Assert.Equal(HttpStatusCode.Created,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var issued = await response.Content.ReadFromJsonAsync<JsonElement>();
        var key = issued.GetProperty("key").GetString()!;
        var id = issued.GetProperty("id").GetGuid();
        var target = path + "/" + id;
        Assert.Equal(HttpStatusCode.Unauthorized,(await owner.GetAsync(identity)).StatusCode);
        Assert.Equal("[]",await other.GetStringAsync(path));
        Assert.Equal(HttpStatusCode.NotFound,(await Write(other,target)).StatusCode);
        agent.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",key);
        Assert.Equal(HttpStatusCode.Unauthorized,(await agent.GetAsync(Me)).StatusCode);
        var result = await agent.GetFromJsonAsync<JsonElement>(identity);
        Assert.Equal(id,result.GetProperty("id").GetGuid());
        Assert.Equal("identity:read",result.GetProperty("scope").GetString());
        var list = await owner.GetStringAsync(path);
        Assert.DoesNotContain(key,list);
        Assert.DoesNotContain("digest",list,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.NoContent,(await Write(owner,target)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await Write(owner,target)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await agent.GetAsync(identity)).StatusCode);
        Assert.Equal(true,await Scalar("SELECT key_digest IS NULL FROM agents WHERE id=$1",id));
        Assert.Equal(3L,await Scalar("SELECT count(*) FROM audit.agent_events WHERE agent_id=$1",id));
    }

    [Fact]
    public async Task ConcurrentRegistrationCannotExceedActiveLimit()
    {
        using var site = Site();
        using var client = Browser(site);
        var buyer = await CreateShopper(client);
        const string path = "/api/v1/me/agents";
        var token = await client.GetFromJsonAsync<JsonElement>(Auth+"csrf");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN",token.GetProperty("token").GetString());
        var results = await Task.WhenAll(Enumerable.Range(1,10).Select(n =>
            client.PostAsJsonAsync(path,new { name = $"Scout {n}" })));
        Assert.Equal(5,results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5,results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(5L,await Scalar("SELECT count(*) FROM agents WHERE owner_id=$1",buyer));
    }
}
