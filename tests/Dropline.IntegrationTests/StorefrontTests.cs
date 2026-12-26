using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed partial class ReservationTests
{
    [Theory]
    [InlineData("/", "text/html")]
    [InlineData("/shop.css", "text/css")]
    [InlineData("/shop.js", "text/javascript")]
    [InlineData("/mandates.js", "text/javascript")]
    [InlineData("/runner.svg", "image/svg+xml")]
    [InlineData("/low.svg", "image/svg+xml")]
    public async Task PublicStorefrontRequiresHttps(string path, string type)
    {
        using var site = Site();
        using var client = Browser(site);
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(type, response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.NotEmpty(await response.Content.ReadAsStringAsync());
        using var plain = site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.BadRequest, (await plain.GetAsync(path)).StatusCode);
    }
}
