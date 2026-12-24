using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

if (args.Length is < 2 or > 3 || !long.TryParse(args[1],out var cap) || cap <= 0 ||
    (args.Length==3 && args[2] is not ("--buy" or "--ask")))
{
    Console.Error.WriteLine("Usage: Dropline.Agent <name-or-sku> <maximum-cents> [--buy | --ask]");
    return 2;
}
var server = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
    "../../../../Dropline.Mcp/bin",new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,
    "net10.0/Dropline.Mcp.dll"));
if (!File.Exists(server)) { Console.Error.WriteLine("Build the solution before running the client."); return 2; }
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
var ct = timeout.Token;
try
{
    var buy = args is [_, _, "--buy"];
    var query = args is [_, _, "--ask"] ? await OllamaSearch.Extract(args[0], ct) : args[0];
    var options = new StdioClientTransportOptions
    {
        Name = "Dropline", Command = "dotnet", Arguments = [server, buy ? "--allow-purchase" : "--read-only"],
        EnvironmentVariables = new Dictionary<string,string?>
        {
            ["DROPLINE_AGENT_KEY"] = Environment.GetEnvironmentVariable("DROPLINE_AGENT_KEY"),
            ["DROPLINE_MANDATE"] = Environment.GetEnvironmentVariable("DROPLINE_MANDATE"),
            ["DROPLINE_DEMO_PORT"] = Environment.GetEnvironmentVariable("DROPLINE_DEMO_PORT")
        }
    };
    await using var client = await McpClient.CreateAsync(new StdioClientTransport(options),cancellationToken:ct);
    var tools = await client.ListToolsAsync(cancellationToken:ct);
    if (!tools.Select(t=>t.Name).ToHashSet().SetEquals(["list_my_mandates","search_products",
        "get_drop_status","join_queue","reserve_item","checkout","get_order"]))
        throw new InvalidOperationException("Unexpected tool set.");

    async Task<JsonElement> Call(string name,Dictionary<string,object?> input)
    {
        var reply = await client.CallToolAsync(name,input,cancellationToken:ct);
        if (reply.IsError==true) throw new InvalidOperationException("Tool failed.");
        return JsonSerializer.Deserialize<JsonElement>(reply.Content.OfType<TextContentBlock>().Single().Text!);
    }

    var scope = await Call("list_my_mandates",new());
    var maximum = Math.Min(cap,scope.GetProperty("remainingCents").GetInt64());
    var sku = scope.GetProperty("sku").GetString();
    var products = await Call("search_products",new() { ["query"]=query,
        ["category"]=scope.GetProperty("category").GetString() });
    var candidates = products.EnumerateArray().Where(item =>
        item.GetProperty("currency").GetString()=="USD" && item.GetProperty("state").GetString()=="open" &&
        item.GetProperty("priceCents").GetInt64()<=maximum &&
        (sku=="" || item.GetProperty("sku").GetString()==sku))
        .OrderBy(item=>item.GetProperty("priceCents").GetInt64()).ThenBy(item=>item.GetProperty("dropId").GetGuid());
    var choice = candidates.FirstOrDefault();
    if (choice.ValueKind==JsonValueKind.Undefined)
    {
        Console.WriteLine("No matching open release within budget.");
        return 3;
    }
    var drop = choice.GetProperty("dropId").GetGuid();
    var info = await Call("get_drop_status",new() { ["drop_id"]=drop });
    if (info.GetProperty("available").GetInt32()<=0) return 3;
    Console.WriteLine(JsonSerializer.Serialize(new { dropId=drop,sku=choice.GetProperty("sku"),
        priceCents=choice.GetProperty("priceCents") }));
    if (!buy) return 0;
    while (true)
    {
        var place = await Call("join_queue",new() { ["drop_id"]=drop });
        if (place.GetProperty("state").GetString()=="admitted") break;
        await Task.Delay(3000,ct);
    }
    var request = Guid.NewGuid();
    var hold = await Call("reserve_item",new() { ["drop_id"]=drop,["qty"]=1,["request_id"]=request });
    if (hold.GetProperty("amountCents").GetInt64()>maximum) return 3;
    var order = await Call("checkout",new() { ["hold_id"]=hold.GetProperty("holdId").GetGuid() });
    var id = order.GetProperty("orderId").GetGuid();
    do
    {
        order = await Call("get_order",new() { ["order_id"]=id });
        if (order.GetProperty("status").GetString()!="processing") break;
        await Task.Delay(2000,ct);
    } while (true);
    Console.WriteLine(order.GetRawText());
    return order.GetProperty("status").GetString() is "paid" or "pending" ? 0 : 4;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Shopping stopped ({ex.GetType().Name}). Check the local API, credentials and owner activity before retrying.");
    return 1;
}
