using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dropline.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StackExchange.Redis;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed partial class ReservationTests
{
    private static string PathFor(Guid drop) => $"/api/v1/drops/{drop}";
    private static ConnectionMultiplexer Redis() => WaitingRoom.Connect(
        Environment.GetEnvironmentVariable("ConnectionStrings__queue")
        ?? throw new InvalidOperationException("Run node tests/ReservationRace/dotnet.mjs for disposable Redis"));

    private async Task<Sale> SaleFor(Guid id) => Assert.Single(await new SaleStore(fixture.Api).Catalog(id));

    private static async Task<HttpResponseMessage> Submit(HttpClient client, Guid drop, Guid key, string pass,
        string? csrf = null)
    {
        var token = csrf ?? (await client.GetFromJsonAsync<JsonElement>(Auth+"csrf")).GetProperty("token").GetString();
        using var request = new HttpRequestMessage(HttpMethod.Post, PathFor(drop)+"/reservations");
        request.Headers.Add("X-CSRF-TOKEN", token);
        request.Headers.Add("Idempotency-Key",key.ToString());
        request.Content = JsonContent.Create(new { admissionToken = pass });
        return await client.SendAsync(request);
    }

    private static async Task<string> Admit(HttpClient client, WaitingRoom room, Sale sale)
    {
        await room.Tick(sale);
        var joined = await Write(client,PathFor(sale.Id)+"/queue/join",new {});
        Assert.Equal(HttpStatusCode.OK,joined.StatusCode);
        Assert.Equal(1,await room.Tick(sale));
        var response = await Write(client,PathFor(sale.Id)+"/admission",new {});
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("admissionToken").GetString()!;
    }

    [Fact]
    public async Task ThousandQueueEntriesHaveUniquePositionsAndFirstBatchPreservesOrder()
    {
        using var redis = Redis();
        var room = new WaitingRoom(redis);
        var sale = await SaleFor(await NewDrop(500));
        await room.Tick(sale);
        var customers = Enumerable.Range(0,1000).Select(_ => Guid.NewGuid()).ToArray();
        var arrivals = await Task.WhenAll(customers.Select(async id =>
            (Id:id, Rank:(await room.Position(sale.Id,id,true)).Position)));
        var ordered = arrivals.OrderBy(x => x.Rank).ToArray();
        Assert.Equal(Enumerable.Range(1,1000).Select(i => (long?)i),ordered.Select(x => x.Rank));
        var duplicates = await Task.WhenAll(Enumerable.Range(0,32)
            .Select(_ => room.Position(sale.Id,ordered[55].Id,true)));
        Assert.All(duplicates,p => Assert.Equal(56L,p.Position));
        var batches = await Task.WhenAll(room.Tick(sale),room.Tick(sale));
        Assert.Equal(50,batches.Sum());
        foreach (var buyer in ordered.Take(50))
            Assert.Equal("admitted",(await room.Position(sale.Id,buyer.Id)).State);
        Assert.Equal(1L,(await room.Position(sale.Id,ordered[50].Id)).Position);
        Assert.True(await room.StreamLease(customers[0],Guid.NewGuid()));
        Assert.True(await room.StreamLease(customers[0],Guid.NewGuid()));
        Assert.False(await room.StreamLease(customers[0],Guid.NewGuid()));
    }

    [Fact]
    public async Task RealQueueProtectsReservationAndReplaysFiftyConcurrentRetries()
    {
        using var site = Site();
        using var client = Browser(site);
        using var other = Browser(site);
        using var redis = Redis();
        var room = new WaitingRoom(redis);
        var drop = await NewDrop(1);
        var sale = await SaleFor(drop);
        var key = Guid.NewGuid();
        var path = PathFor(drop);
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync(path+"/queue")).StatusCode);
        var customer = await CreateShopper(client);
        await CreateShopper(other);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync(path+"/queue/join",null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await Submit(client,drop,Guid.NewGuid(),"bogus")).StatusCode);
        var pass = await Admit(client,room,sale);
        var stream = await client.GetStringAsync(path+"/queue/stream");
        Assert.Contains("event: admission",stream);
        Assert.DoesNotContain("admissionToken",stream);
        Assert.Equal(HttpStatusCode.Forbidden,(await Submit(other,drop,key,pass)).StatusCode);
        var alternate = await NewDrop();
        Assert.Equal(HttpStatusCode.Forbidden,(await Submit(client,alternate,Guid.NewGuid(),pass)).StatusCode);
        var csrf = (await client.GetFromJsonAsync<JsonElement>(Auth+"csrf")).GetProperty("token").GetString();
        var results = await Task.WhenAll(Enumerable.Range(0,50).Select(_ => Submit(client,drop,key,pass,csrf)));
        Assert.All(results,r => Assert.Equal(HttpStatusCode.Created,r.StatusCode));
        var bodies = await Task.WhenAll(results.Select(r => r.Content.ReadAsStringAsync()));
        Assert.Single(bodies.Distinct());
        var id = JsonSerializer.Deserialize<JsonElement>(bodies[0]).GetProperty("id").GetGuid();
        await AssertInventory(drop,1);
        Assert.False(await new SaleStore(fixture.Api).Eligible(customer,drop));
        Assert.Equal(HttpStatusCode.UnprocessableEntity,(await Submit(client,alternate,key,pass)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await Submit(client,drop,Guid.NewGuid(),pass)).StatusCode);
        var cancel = Me+"/reservations/"+id;
        Assert.Equal(HttpStatusCode.NotFound,(await Write(other,cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await Write(client,cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await Write(client,cancel)).StatusCode);
        await AssertInventory(drop,0);
        Assert.Equal(2L, await Scalar("SELECT count(*) FROM reservation_events WHERE reservation_id=$1",id));
        Assert.Equal(HttpStatusCode.Created,(await Submit(client,drop,key,pass)).StatusCode);
        await AssertInventory(drop,0);
    }

    [Fact]
    public async Task TimeoutsAndLostQueueStateInvalidateCredentials()
    {
        using var redis = Redis();
        var room = new WaitingRoom(redis);
        using var site = Site();
        using var client = Browser(site);
        var customer = await CreateShopper(client);
        var sale = await SaleFor(await NewDrop());
        var pass = await Admit(client,room,sale);
        var db = redis.GetDatabase();
        var prefix = $"drop:{{{sale.Id:N}}}:";
        await db.SortedSetAddAsync(prefix+"live",customer.ToString("N"),1);
        Assert.Equal(HttpStatusCode.Forbidden,(await Submit(client,sale.Id,Guid.NewGuid(),pass)).StatusCode);
        await db.KeyDeleteAsync(prefix+"meta");
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await client.GetAsync(PathFor(sale.Id)+"/queue")).StatusCode);
        await room.Tick(sale);
        var next = await Admit(client,room,sale);
        await db.KeyDeleteAsync(prefix+"meta");
        await room.Tick(sale);
        Assert.Equal("rejoin",(await room.Position(sale.Id,customer)).State);
        Assert.Equal(HttpStatusCode.Forbidden,(await Submit(client,sale.Id,Guid.NewGuid(),next)).StatusCode);
        await AssertInventory(sale.Id,0);
    }

    [Fact]
    public async Task RedisOutagePreservesExistingHoldsAndOwnerCanCancel()
    {
        using var redis = Redis();
        var room = new WaitingRoom(redis);
        using var normal = Site();
        using var shopper = Browser(normal);
        var email = NewEmail();
        var password = NewPassword();
        await Register(shopper,email,password);
        await SignIn(shopper,email,password);
        var sale = await SaleFor(await NewDrop());
        var pass = await Admit(shopper,room,sale);
        var key = Guid.NewGuid();
        var result = await Submit(shopper,sale.Id,key,pass);
        var id = (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var offline = Site().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:queue",
            "127.0.0.1:1,abortConnect=false,connectTimeout=200,asyncTimeout=300"));
        using var client = Browser(offline);
        await SignIn(client,email,password);
        var rejected = await Submit(client,sale.Id,Guid.NewGuid(),pass);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,rejected.StatusCode);
        Assert.NotNull(rejected.Headers.RetryAfter);
        await AssertInventory(sale.Id,1);
        Assert.Equal(HttpStatusCode.Created,(await Submit(client,sale.Id,key,pass)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await Write(client,Me+"/reservations/"+id)).StatusCode);
        await AssertInventory(sale.Id,0);
    }

    [Fact]
    public async Task WorkerRestartReleasesOnceAndDoesNotSilentlyRepairDrift()
    {
        var sale = await NewDrop(3);
        var id = Assert.IsType<Guid>(await reserve.ExecuteAsync(sale,Guid.NewGuid()));
        await Scalar("UPDATE reservations SET expires_at=now() WHERE id=$1",id);
        var a = new SaleStore(fixture.Worker);
        var b = new SaleStore(fixture.Worker);
        await Task.WhenAll(a.Sweep(default),b.Sweep(default));
        await AssertInventory(sale,0);
        Assert.Equal(1L,await Scalar("SELECT count(*) FROM reservation_events WHERE reservation_id=$1 AND event='expired'",id));
        await Scalar("UPDATE drops SET held=1 WHERE id=$1",sale);
        try
        {
            Assert.Contains(sale,await a.Drift());
            Assert.Contains(sale,await b.Drift());
        }
        finally { await Scalar("UPDATE drops SET held=0 WHERE id=$1",sale); }
    }

    [Fact]
    public async Task ClosedDropAndExpiredAdmissionCannotAllocate()
    {
        using var site = Site();
        using var client = Browser(site);
        var customer = await CreateShopper(client);
        var sale = await NewDrop();
        var store = new SaleStore(fixture.Api);
        var expired = await store.Allocate(customer,sale,Guid.NewGuid(),"test",Guid.NewGuid(),DateTimeOffset.UtcNow.AddMinutes(-1));
        Assert.Contains("expired",expired);
        await Scalar("UPDATE drops SET closes_at=now() WHERE id=$1",sale);
        var closed = await store.Allocate(customer,sale,Guid.NewGuid(),"test",Guid.NewGuid(),DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Contains("unavailable",closed);
        await AssertInventory(sale,0);
    }
}
