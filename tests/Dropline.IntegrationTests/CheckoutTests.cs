using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dropline.Infrastructure;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed partial class ReservationTests
{
    private static async Task<HttpResponseMessage> Pay(HttpClient client, Guid claim, Guid key,
        string method = "demo_success", string? csrf = null)
    {
        csrf ??= (await client.GetFromJsonAsync<JsonElement>(Auth+"csrf")).GetProperty("token").GetString();
        using var req = new HttpRequestMessage(HttpMethod.Post,"/api/v1/checkout");
        req.Headers.Add("X-CSRF-TOKEN",csrf);
        req.Headers.Add("Idempotency-Key",key.ToString());
        req.Content = JsonContent.Create(new { reservationId = claim, paymentMethod = method });
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task PaymentSurvivesLostReplyAndRepeatedDelivery()
    {
        using var site = Site();
        using var client = Browser(site);
        using var other = Browser(site);
        var buyer = await CreateShopper(client);
        await CreateShopper(other);
        var drop = await NewDrop(1);
        var claim = Assert.IsType<Guid>(await reserve.ExecuteAsync(drop,buyer));
        var key = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NotFound,(await Pay(other,claim,key)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Pay(client,claim,key,"unknown")).StatusCode);
        var csrf = (await client.GetFromJsonAsync<JsonElement>(Auth+"csrf")).GetProperty("token").GetString();
        var replies = await Task.WhenAll(Enumerable.Range(0,50).Select(_ => Pay(client,claim,key,csrf:csrf)));
        Assert.All(replies,r => Assert.Equal(HttpStatusCode.Accepted,r.StatusCode));
        var path = Assert.Single(replies.Select(r => r.Headers.Location!.ToString()).Distinct());
        Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,(await Pay(client,claim,key,"demo_decline")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Pay(client,claim,Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Write(client,Me+"/reservations/"+claim)).StatusCode);
        await Scalar("UPDATE reservations SET expires_at=now() WHERE id=$1",claim);
        await new SaleStore(fixture.Worker).Sweep(default);
        await using var charge = fixture.Worker.CreateCommand("SELECT public.demo_charge()");
        await charge.ExecuteNonQueryAsync();
        Assert.Equal("processing",(await client.GetFromJsonAsync<JsonElement>(path)).GetProperty("status").GetString());
        var a = new OrderWorker(fixture.Worker);
        var b = new OrderWorker(fixture.Worker);
        await Task.WhenAll(a.Payments(),b.Payments());
        var order = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("paid",order.GetProperty("status").GetString());
        Assert.False(order.GetProperty("fulfilled").GetBoolean());
        var id = order.GetProperty("id").GetGuid();
        Assert.Equal(1L,await Scalar("SELECT count(*) FROM demo_payments WHERE order_id=$1",id));
        Assert.Equal(true,await Scalar("SELECT sold=1 AND held=0 FROM drops WHERE id=$1",drop));
        await Scalar("INSERT INTO local_delivery(event_id) SELECT id FROM paid_outbox WHERE order_id=$1",id);
        await Task.WhenAll(a.Fulfillment(),b.Fulfillment());
        Assert.True((await client.GetFromJsonAsync<JsonElement>(path)).GetProperty("fulfilled").GetBoolean());
        Assert.Equal(1L,await Scalar("SELECT count(*) FROM fulfillments WHERE order_id=$1",id));
        Assert.Equal(0L,await Scalar("SELECT count(*) FROM local_delivery d JOIN paid_outbox e ON e.id=d.event_id WHERE e.order_id=$1",id));
        Assert.Equal(path,(await Pay(client,claim,key)).Headers.Location!.ToString());
    }

    [Fact]
    public async Task DeclineReleasesAndExpiredHoldCannotStart()
    {
        using var site = Site();
        using var client = Browser(site);
        var buyer = await CreateShopper(client);
        var drop = await NewDrop(1);
        var claim = Assert.IsType<Guid>(await reserve.ExecuteAsync(drop,buyer));
        var response = await Pay(client,claim,Guid.NewGuid(),"demo_decline");
        Assert.Equal(HttpStatusCode.Accepted,response.StatusCode);
        var worker = new OrderWorker(fixture.Worker);
        await worker.Payments();
        await worker.Fulfillment();
        var order = await client.GetFromJsonAsync<JsonElement>(response.Headers.Location);
        Assert.Equal("declined",order.GetProperty("status").GetString());
        Assert.False(order.GetProperty("fulfilled").GetBoolean());
        Assert.Equal(0L,await Scalar("SELECT count(*) FROM paid_outbox WHERE order_id=$1",order.GetProperty("id").GetGuid()));
        await AssertInventory(drop,0);
        var retry = Assert.IsType<Guid>(await reserve.ExecuteAsync(drop,buyer));
        await Scalar("UPDATE reservations SET expires_at=now() WHERE id=$1",retry);
        Assert.Equal(HttpStatusCode.Conflict,(await Pay(client,retry,Guid.NewGuid())).StatusCode);
    }
}
