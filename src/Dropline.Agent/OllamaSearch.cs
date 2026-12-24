using System.Net.Http.Json;
using System.Text.Json;

internal static class OllamaSearch
{
    internal const string Model = "qwen2.5:0.5b";
    public static async Task<string> Extract(string prompt, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 400)
            throw new ArgumentException("Use a short product request.");

        using var http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false
        }) { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 32768 };
        var request = new
        {
            model = Model,
            stream = false,
            options = new { temperature = 0, num_predict = 64, num_ctx = 1024 },
            format = new
            {
                type = "object",
                properties = new { query = new { type = "string" } },
                required = new[] { "query" },
                additionalProperties = false
            },
            messages = new[]
            {
                new { role = "system", content = "Extract only the exact product name or SKU from the user text. Return JSON with key query. Copy a literal substring. Omit prices and verbs. If absent return an empty string." },
                new { role = "user", content = prompt }
            }
        };
        using var response = await http.PostAsJsonAsync("http://127.0.0.1:11434/api/chat", request, ct);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        return Validate(prompt, body.GetProperty("message").GetProperty("content").GetString()!);
    }

    internal static string Validate(string prompt, string content)
    {
        var plan = JsonSerializer.Deserialize<JsonElement>(content);
        if (plan.ValueKind != JsonValueKind.Object || plan.EnumerateObject().Count() != 1 ||
            !plan.TryGetProperty("query", out var field) || field.ValueKind != JsonValueKind.String ||
            field.GetString()?.Trim() is not { Length: > 0 and <= 100 } query ||
            query.Any(char.IsControl) || !prompt.Contains(query, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid product query.");
        return query;
    }
}
