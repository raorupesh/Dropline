internal static class Storefront
{
    public static void MapStorefront(this WebApplication app)
    {
        Asset("/", "index.html", "text/html");
        Asset("/shop.css", "shop.css", "text/css");
        Asset("/shop.js", "shop.js", "text/javascript");
        Asset("/mandates.js", "mandates.js", "text/javascript");
        Asset("/runner.svg", "runner.svg", "image/svg+xml");
        Asset("/low.svg", "low.svg", "image/svg+xml");

        void Asset(string path, string file, string type)
        {
            using var stream = typeof(Storefront).Assembly.GetManifestResourceStream("Dropline.Api.Storefront." + file)
                ?? throw new InvalidOperationException($"Missing storefront asset {file}");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var bytes = buffer.ToArray();
            app.MapGet(path, (HttpContext h) =>
            {
                if (!h.Request.IsHttps) return Results.BadRequest();
                h.Response.Headers.ContentSecurityPolicy =
                    "default-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
                h.Response.Headers.XContentTypeOptions = "nosniff";
                h.Response.Headers.CacheControl = "no-store";
                return Results.Bytes(bytes, type + "; charset=utf-8");
            });
        }
    }
}
