using System.Security.Claims;
using System.Threading.RateLimiting;
using Dropline.Application;
using Dropline.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class CustomerSecurity
{
    internal const string Scheme = "Customer";

    public static void AddCustomerSecurity(this IServiceCollection services, string? connection)
    {
        services.AddDbContext<Accounts>(options => options.UseNpgsql(connection));
        services.AddIdentityCore<IdentityUser<Guid>>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 15;
            options.Password.RequireDigit = options.Password.RequireLowercase =
                options.Password.RequireUppercase = options.Password.RequireNonAlphanumeric = false;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        }).AddEntityFrameworkStores<Accounts>().AddDefaultTokenProviders();
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromMinutes(15));
        services.AddAntiforgery(o =>
        {
            o.Cookie.Name = "__Host-dropline.csrf";
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.HeaderName = "X-CSRF-TOKEN";
        });
        services.AddAuthentication(Scheme).AddCookie(Scheme, options =>
        {
            options.Cookie.Name = "__Host-dropline.auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.Path = "/";
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events.OnValidatePrincipal = Validate;
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });
        services.AddAuthorization();
        services.AddSingleton(_ => PartitionedRateLimiter.Create<Guid, Guid>(id =>
            RateLimitPartition.GetFixedWindowLimiter(id, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 3, Window = TimeSpan.FromHours(1)
            })));
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            void Limit(string policy, int count, TimeSpan window) =>
                o.AddPolicy(policy, http => RateLimitPartition.GetFixedWindowLimiter(
                    http.Connection.RemoteIpAddress?.ToString() ?? "local",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = count, Window = window }));
            Limit("agents", 60, TimeSpan.FromMinutes(1));
            Limit("register", 5, TimeSpan.FromHours(1));
            Limit("login", 10, TimeSpan.FromMinutes(1));
            Limit("recovery", 3, TimeSpan.FromHours(1));
            Limit("cancel", 200, TimeSpan.FromMinutes(1));
        });
    }

    private static async Task Validate(CookieValidatePrincipalContext validation)
    {
        var http = validation.HttpContext;
        var source = http.RequestServices.GetService<NpgsqlDataSource>();
        if (!http.Request.Path.StartsWithSegments("/api") || source is null ||
            !Guid.TryParse(validation.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var user) ||
            !Guid.TryParse(validation.Principal?.FindFirstValue("sid"), out var sid))
        {
            validation.RejectPrincipal();
            return;
        }

        await using var cmd = source.CreateCommand("""
            UPDATE identity.sessions AS s SET last_seen = now()
            FROM identity.users u JOIN public.customers c ON c.user_id=u."Id"
            WHERE s.id=$1 AND s.user_id=$2 AND s.user_id=u."Id" AND s.stamp=u."SecurityStamp"
              AND c.active AND s.revoked_at IS NULL
              AND s.last_seen > now()-interval '30 minutes' AND s.issued_at > now()-interval '8 hours'
            RETURNING c.id,c.display_name
            """);
        cmd.Parameters.AddWithValue(sid);
        cmd.Parameters.AddWithValue(user);
        await using var reader = await cmd.ExecuteReaderAsync(http.RequestAborted);
        if (!await reader.ReadAsync(http.RequestAborted))
        {
            validation.RejectPrincipal();
            return;
        }
        http.Items[typeof(CustomerContext)] = new CustomerContext(user, reader.GetGuid(0), sid, reader.GetString(1));
    }

    public static void MapCustomerSecurity(this WebApplication app)
    {
        app.UseRouting();
        app.Use(Dropline.ServiceDefaults.CommerceTelemetry.ObserveRequest);
        var audit = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Dropline.AgentAudit");
        app.Use(async (http, next) =>
        {
            var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            if (route?.StartsWith("/api/v1/agent/", StringComparison.OrdinalIgnoreCase) == true)
            {
                // Only the route template and status are recorded, including rate-limit refusals.
                http.Response.OnStarting(() =>
                {
                    audit.LogInformation("Agent request {Route} returned {Status}", route, http.Response.StatusCode);
                    return Task.CompletedTask;
                });
            }
            await next();
        });
        app.UseRateLimiter();
        app.Use(async (http, next) =>
        {
            if (http.GetEndpoint() is null || !http.Request.Path.StartsWithSegments("/api"))
            {
                await next();
                return;
            }
            http.Response.Headers.CacheControl = "no-store";
            if (!http.Request.IsHttps)
            {
                http.Response.StatusCode = 400;
                return;
            }
            try
            {
                await next();
            }
            catch (Exception e) when (!http.Response.HasStarted &&
                e is NpgsqlException or DbUpdateException or TimeoutException or StackExchange.Redis.RedisException)
            {
                http.Response.Headers.RetryAfter = "3";
                http.Response.StatusCode = 503;
            }
        });
        app.UseAuthentication();
        app.UseAuthorization();
        var auth = app.MapGroup("/api/v1/auth");
        auth.MapGet("/csrf", (HttpContext h, IAntiforgery anti) =>
            Results.Ok(new { token = anti.GetAndStoreTokens(h).RequestToken }));
        auth.AddEndpointFilter(VerifyWrite);
        auth.MapPost("/register", AccountActions.Register).RequireRateLimiting("register");
        auth.MapPost("/login", AccountActions.Login).RequireRateLimiting("login");
        auth.MapPost("/logout", AccountActions.Logout).RequireAuthorization();
        auth.MapPost("/forgot-password", AccountActions.Forgot).RequireRateLimiting("recovery");
        auth.MapPost("/reset-password", AccountActions.Reset).RequireRateLimiting("recovery");

        var me = app.MapGroup("/api/v1/me").RequireAuthorization();
        me.AddEndpointFilter(VerifyWrite);
        me.MapGet("", (HttpContext h) => Results.Ok(new { Current(h).CustomerId, Current(h).DisplayName }));
        me.MapGet("/sessions", AccountActions.Sessions);
        me.MapDelete("/sessions/{id:guid}", AccountActions.Revoke);
        me.MapGet("/reservations", (HttpContext h, Accounts db) => AccountActions.Read(h, db, null));
        me.MapGet("/reservations/{id:guid}", (HttpContext h, Accounts db, Guid id) => AccountActions.Read(h, db, id));
    }

    internal static CustomerContext Current(HttpContext http) =>
        (CustomerContext)http.Items[typeof(CustomerContext)]!;

    internal static async ValueTask<object?> VerifyWrite(EndpointFilterInvocationContext invocation,
        EndpointFilterDelegate next)
    {
        var h = invocation.HttpContext;
        if (!HttpMethods.IsGet(h.Request.Method) &&
            !await h.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(h))
            return Results.BadRequest();
        if (h.RequestServices.GetService<NpgsqlDataSource>() is null && h.Request.Method != "GET")
            return Results.StatusCode(503);
        return await next(invocation);
    }
}
