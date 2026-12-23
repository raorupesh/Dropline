using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;

namespace Dropline.IntegrationTests;

public sealed partial class ReservationTests
{
    private sealed class LogProbe : ILoggerProvider, ILogger
    {
        public readonly ConcurrentQueue<string> Messages = new();
        public ILogger CreateLogger(string category) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception,
            Func<TState, Exception?, string> format) => Messages.Enqueue(format(state, exception) + exception);
    }

    [Fact]
    public async Task ResetInvalidatesSessionsAndTokenWithoutLoggingSecrets()
    {
        var probe = new LogProbe();
        using var site = Site().WithWebHostBuilder(builder =>
            builder.ConfigureLogging(logs => logs.AddProvider(probe)));
        using var client = Browser(site);
        var email = NewEmail();
        var password = NewPassword();
        await Register(client, email, password);
        var cookie = await SignIn(client, email, password);
        using var anonymous = Browser(site);
        var request = await Write(anonymous, Auth + "forgot-password", new { email });
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        Assert.Empty(await request.Content.ReadAsStringAsync());

        // Simulate delivery through a trusted channel. Never expose a token via the API.
        using var scope = site.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser<Guid>>>();
        var user = await manager.FindByEmailAsync(email);
        var token = await manager.GeneratePasswordResetTokenAsync(user!);
        var newPassword = NewPassword();
        var reset = new { email, token, newPassword };
        Assert.Equal(HttpStatusCode.NoContent, (await Write(anonymous, Auth + "reset-password", reset)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(anonymous, Auth + "reset-password", reset)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Me)).StatusCode);
        await SignIn(anonymous, email, newPassword);

        var audit = Assert.IsType<string>(await Scalar("""
            SELECT string_agg(row_to_json(e)::text,',') FROM audit.security_events e WHERE user_id=$1
            """, user!.Id));
        Assert.Contains("password.changed", audit);
        Assert.NotEmpty(probe.Messages);
        foreach (var marker in new[] { password, newPassword, cookie.Split('=', 2)[1], token })
        {
            // On failure report only the channel, never the captured credential.
            if (audit.Contains(marker)) Assert.Fail("Sensitive marker present in audit history.");
            if (probe.Messages.Any(m => m.Contains(marker))) Assert.Fail("Sensitive marker present in logs.");
        }
    }

    [Fact]
    public async Task ApiCannotReadOrModifyAuditHistory()
    {
        foreach (var sql in new[] { "SELECT * FROM audit.security_events LIMIT 0",
                 "UPDATE audit.security_events SET event='changed' WHERE false",
                 "DELETE FROM audit.security_events WHERE false" })
        {
            await using var cmd = fixture.Api.CreateCommand(sql);
            var failure = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
        }
    }
}
