using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dropline.Infrastructure;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed partial class ReservationTests
{
    private static Task<HttpResponseMessage> Step(HttpClient client,string action,string mandate,
        Guid target,Guid requestId=default,int quantity=1) =>
        client.PostAsJsonAsync("/api/v1/agent/tools/"+action,new { mandate,target,requestId,quantity });

    [Fact]
    public async Task AgentHoldRequiresAdmissionAndIsBoundToItsPermission()
    {
        using var site = Site();
        using var owner = Browser(site);
        using var agent = Browser(site);
        using var sibling = Browser(site);
        var buyer = await CreateShopper(owner);
        var pass = await Grant(owner,await Pair(owner,agent),5000,1);
        var foreign = await Grant(owner,await Pair(owner,sibling),5000,0);
        using var cache = Redis();
        var room = new WaitingRoom(cache);
        var drop = await NewDrop(1);
        var sale = await SaleFor(drop);
        await room.Tick(sale);
        var key = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Unauthorized,(await Step(owner,"join",pass,drop)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await Step(sibling,"join",pass,drop)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Step(agent,"reserve",pass,drop,key)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Step(agent,"join",pass,drop)).StatusCode);
        Assert.Equal(1L,(await room.Position(drop,buyer)).Position);
        Assert.Equal(1,await room.Tick(sale));
        Assert.Equal(HttpStatusCode.BadRequest,(await Step(agent,"reserve",pass,drop,key,2)).StatusCode);
        var hold = await Step(agent,"reserve",pass,drop,key);
        Assert.Equal(HttpStatusCode.OK,hold.StatusCode);
        var id = (await hold.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("holdId").GetGuid();
        Assert.Equal(id,(await (await Step(agent,"reserve",pass,drop,key)).Content
            .ReadFromJsonAsync<JsonElement>()).GetProperty("holdId").GetGuid());
        Assert.Equal(0L,await Scalar("SELECT count(*) FROM orders WHERE customer_id=$1",buyer));
        Assert.Equal(HttpStatusCode.NotFound,(await Step(sibling,"checkout",foreign,id)).StatusCode);
        var replies = await Task.WhenAll(Enumerable.Range(0,5).Select(_=>Step(agent,"checkout",pass,id)));
        Assert.All(replies,r=>Assert.Equal(HttpStatusCode.Accepted,r.StatusCode));
        var attempt = (await replies[0].Content.ReadFromJsonAsync<JsonElement>()).GetProperty("orderId").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound,(await Step(sibling,"order",foreign,attempt)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Write(owner,Policies+"/reviews/"+attempt,new { approve=true })).StatusCode);
        await new OrderWorker(fixture.Worker).Payments();
        var result = await Step(agent,"order",pass,attempt);
        Assert.Equal("paid",(await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal(1L,await Scalar("SELECT count(*) FROM orders WHERE customer_id=$1",buyer));
    }

    [Fact]
    public async Task AgentCheckoutRechecksBudgetAcrossExistingHolds()
    {
        using var site = Site();
        using var owner = Browser(site);
        using var agent = Browser(site);
        var buyer = await CreateShopper(owner);
        var pass = await Grant(owner,await Pair(owner,agent),15000,0);
        using var cache = Redis();
        var room = new WaitingRoom(cache);
        async Task<Guid> Reserve(int price)
        {
            var drop = await OpenFor(room,buyer,price);
            var response = await Step(agent,"reserve",pass,drop,Guid.NewGuid());
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("holdId").GetGuid();
        }
        var first = await Reserve(14000);
        var second = await Reserve(4000);
        var results = await Task.WhenAll(Step(agent,"checkout",pass,first),Step(agent,"checkout",pass,second));
        Assert.Single(results,r=>r.StatusCode==HttpStatusCode.Accepted);
        Assert.Single(results,r=>r.StatusCode==HttpStatusCode.Conflict);
        Assert.Equal(1L,await Scalar("SELECT count(*) FROM orders WHERE customer_id=$1",buyer));
    }
}
