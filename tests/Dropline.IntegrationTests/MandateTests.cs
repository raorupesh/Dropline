using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dropline.Infrastructure;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed partial class ReservationTests
{
    private const string Policies = "/api/v1/me/mandates";
    private static async Task<Guid> Pair(HttpClient owner,HttpClient agent)
    {
        var created = await Write(owner,Me+"/agents",new { name="Scout" });
        var issued = await created.Content.ReadFromJsonAsync<JsonElement>();
        agent.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            issued.GetProperty("key").GetString());
        return issued.GetProperty("id").GetGuid();
    }

    private static async Task<string> Grant(HttpClient owner,Guid id,long cap,long threshold,string sku="demo")
    {
        var response = await Write(owner,Me+"/agents/"+id+"/mandates",
            new { category="other",sku,capCents=cap,thresholdCents=threshold,minutes=15 });
        Assert.Equal(HttpStatusCode.Created,response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mandate").GetString()!;
    }

    private static Task<HttpResponseMessage> Buy(HttpClient agent,string mandate,Guid dropId,Guid key)
    {
        var req = new HttpRequestMessage(HttpMethod.Post,"/api/v1/agent/purchases");
        req.Headers.Add("Idempotency-Key",key.ToString());
        req.Content = JsonContent.Create(new { mandate,dropId });
        return agent.SendAsync(req);
    }

    private async Task<Guid> OpenFor(WaitingRoom room,Guid buyer,int price)
    {
        var drop = await NewDrop(1);
        await Scalar("UPDATE drops SET price_cents=$1 WHERE id=$2",price,drop);
        var sale = await SaleFor(drop);
        await room.Tick(sale);
        await room.Position(drop,buyer,true);
        Assert.Equal(1,await room.Tick(sale));
        return drop;
    }

    [Fact]
    public async Task AgentJoinsSharedQueueAndMandateRevocationReleasesPendingHold()
    {
        using var site = Site();
        using var owner = Browser(site);
        using var other = Browser(site);
        using var agent = Browser(site);
        var buyer = await CreateShopper(owner);
        await CreateShopper(other);
        var id = await Pair(owner,agent);
        var issue = Me+"/agents/"+id+"/mandates";
        Assert.Equal(HttpStatusCode.BadRequest,(await Write(owner,issue,
            new { category="other",capCents=5000,minutes=15 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Write(owner,issue,
            new { category="other",capCents=5000,thresholdCents=5001,minutes=15 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Write(other,issue,
            new { category="other",capCents=5000,thresholdCents=1,minutes=15 })).StatusCode);
        var pass = await Grant(owner,id,5000,5000);
        using var redis = Redis();
        var room = new WaitingRoom(redis);
        var drop = await NewDrop(1);
        var sale = await SaleFor(drop);
        await room.Tick(sale);
        var key = Guid.NewGuid();
        var queued = await Buy(agent,pass,drop,key);
        Assert.Equal(HttpStatusCode.Accepted,queued.StatusCode);
        Assert.Equal("waiting",(await queued.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetString());
        Assert.Equal(1L,(await room.Position(drop,buyer)).Position);
        Assert.Equal(1,await room.Tick(sale));
        var replies = await Task.WhenAll(Enumerable.Range(0,5).Select(_ => Buy(agent,pass,drop,key)));
        Assert.All(replies,r => Assert.Equal(HttpStatusCode.Accepted,r.StatusCode));
        var bodies = await Task.WhenAll(replies.Select(r => r.Content.ReadAsStringAsync()));
        Assert.Single(bodies.Distinct());
        var policy = (await owner.GetFromJsonAsync<JsonElement>(Policies))[0];
        Assert.Equal(5000,policy.GetProperty("reservedCents").GetInt32());
        Assert.Equal(0,policy.GetProperty("spentCents").GetInt32());
        var path = Policies+"/"+policy.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound,(await Write(other,path)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await Write(owner,path)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await Write(owner,path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await Buy(agent,pass,drop,key)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await agent.GetAsync("/api/v1/agent/me")).StatusCode);
        await AssertInventory(drop,0);
        Assert.Equal(0L,await Scalar("SELECT count(*) FROM orders WHERE customer_id=$1",buyer));
    }

    [Fact]
    public async Task SignedScopeAndConcurrentBudgetAreEnforced()
    {
        using var site = Site();
        using var owner = Browser(site);
        using var agent = Browser(site);
        using var sibling = Browser(site);
        var buyer = await CreateShopper(owner);
        var id = await Pair(owner,agent);
        await Pair(owner,sibling);
        var pass = await Grant(owner,id,15000,0);
        using var redis = Redis();
        var room = new WaitingRoom(redis);
        var a = await OpenFor(room,buyer,14000);
        var b = await OpenFor(room,buyer,4000);
        Assert.Equal(HttpStatusCode.Forbidden,(await Buy(sibling,pass,a,Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await Buy(agent,pass+"x",a,Guid.NewGuid())).StatusCode);
        var other = await Grant(owner,id,15000,0,"different");
        Assert.Equal(HttpStatusCode.Forbidden,(await Buy(agent,other,a,Guid.NewGuid())).StatusCode);
        var drops = new[] { a,b };
        var keys = new[] { Guid.NewGuid(),Guid.NewGuid() };
        var responses = await Task.WhenAll(Buy(agent,pass,a,keys[0]),Buy(agent,pass,b,keys[1]));
        var winner = Array.FindIndex(responses,r => r.StatusCode==HttpStatusCode.Accepted);
        Assert.InRange(winner,0,1);
        Assert.Equal(HttpStatusCode.Conflict,responses[1-winner].StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Buy(agent,pass,drops[1-winner],keys[winner])).StatusCode);
        await new OrderWorker(fixture.Worker).Payments();
        var replay = await Buy(agent,pass,drops[winner],keys[winner]);
        Assert.Equal("paid",(await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal(1L,await Scalar("SELECT count(*) FROM orders WHERE customer_id=$1",buyer));
    }

    [Fact]
    public async Task ThresholdApprovalIsOwnerOnlyAndDenialReleasesOneAllocation()
    {
        using var site = Site();
        using var owner = Browser(site);
        using var other = Browser(site);
        using var agent = Browser(site);
        var buyer = await CreateShopper(owner);
        await CreateShopper(other);
        var id = await Pair(owner,agent);
        var pass = await Grant(owner,id,25000,15000);
        using var redis = Redis();
        var room = new WaitingRoom(redis);
        var a = await OpenFor(room,buyer,10000);
        Assert.Equal(HttpStatusCode.Accepted,(await Buy(agent,pass,a,Guid.NewGuid())).StatusCode);
        await new OrderWorker(fixture.Worker).Payments();
        var b = await OpenFor(room,buyer,5000);
        var response = await Buy(agent,pass,b,Guid.NewGuid());
        var pending = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("pending",pending.GetProperty("status").GetString());
        var path = Policies+"/reviews/"+pending.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.PostAsJsonAsync(path,new { approve=true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Write(owner,path,new {})).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await agent.PostAsJsonAsync(path,new { approve=true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Write(other,path,new { approve=true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Write(owner,path,new { approve=false })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Write(owner,path,new { approve=true })).StatusCode);
        await AssertInventory(b,0);
        var policy = (await owner.GetFromJsonAsync<JsonElement>(Policies))[0];
        Assert.Equal(10000,policy.GetProperty("spentCents").GetInt32());
        Assert.Equal(0,policy.GetProperty("reservedCents").GetInt32());
    }

    [Fact]
    public async Task ApprovalExpiryAndRevocationRespectPaymentCutoff()
    {
        using var site = Site();
        using var owner = Browser(site);
        using var agent = Browser(site);
        var buyer = await CreateShopper(owner);
        var id = await Pair(owner,agent);
        var pass = await Grant(owner,id,20000,1);
        using var redis = Redis();
        var room = new WaitingRoom(redis);
        async Task<Guid> Pending(Guid drop)
        {
            var result = await Buy(agent,pass,drop,Guid.NewGuid());
            return (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        var first = await OpenFor(room,buyer,1000);
        var approval = await Pending(first);
        Assert.Equal(HttpStatusCode.OK,(await Write(owner,Policies+"/reviews/"+approval,new { approve=true })).StatusCode);
        var second = await OpenFor(room,buyer,1000);
        var stale = await Pending(second);
        await Scalar("UPDATE delegations SET deadline=now() WHERE id=$1",stale);
        await using var expireReview = fixture.Worker.CreateCommand("SELECT public.timeout_review()");
        Assert.Equal(true,await expireReview.ExecuteScalarAsync());
        await AssertInventory(second,0);
        var third = await OpenFor(room,buyer,1000);
        await Pending(third);
        Assert.Equal(HttpStatusCode.NoContent,(await Write(owner,Me+"/agents/"+id)).StatusCode);
        await AssertInventory(third,0);
        await new OrderWorker(fixture.Worker).Payments();
        Assert.Equal(1,await Scalar("SELECT sold FROM drops WHERE id=$1",first));
    }
}
