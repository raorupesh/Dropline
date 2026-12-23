using System.Security.Claims;
using System.Threading.RateLimiting;
using Dropline.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static CustomerSecurity;
using User = Microsoft.AspNetCore.Identity.IdentityUser<System.Guid>;

internal static class AccountActions
{
    internal sealed record Registration(string Email, string Password, string DisplayName);
    internal sealed record Credentials(string Email, string Password);
    internal sealed record Recovery(string Email);
    internal sealed record ResetRequest(string Email, string Token, string NewPassword);
    internal sealed record Session(Guid Id, DateTime IssuedAt, DateTime LastSeen, bool IsCurrent);
    internal sealed record Hold(Guid Id, Guid DropId, long PriceCents, string Currency, string State, DateTime ExpiresAt);

    private static Task Audit(Accounts db, HttpContext h, string code, Guid? user = null) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO audit.security_events(user_id,event,correlation_id)
            VALUES ({user}::uuid,{code},{h.TraceIdentifier})
            """);

    private static bool EmailValid(string? email) =>
        email is { Length: > 2 and <= 256 } && email.Contains('@') && email == email.Trim();

    internal static async Task<IResult> Register(Registration body, HttpContext h, Accounts db, UserManager<User> users)
    {
        if (!EmailValid(body.Email) || body.Password is not { Length: >= 15 and <= 256 } ||
            string.IsNullOrWhiteSpace(body.DisplayName) || body.DisplayName.Length > 80)
        {
            await Audit(db, h, "registration.invalid");
            return Results.BadRequest();
        }
        var user = new User { Id = Guid.NewGuid(), UserName = body.Email, Email = body.Email };
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var result = await users.CreateAsync(user, body.Password);
            if (result.Succeeded)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO public.customers(id,user_id,display_name)
                    VALUES ({Guid.NewGuid()},{user.Id},{body.DisplayName.Trim()})
                    """);
                await Audit(db, h, "registration.created", user.Id);
                await tx.CommitAsync();
                return Results.Accepted();
            }
            if (result.Errors.Any(e => e.Code is not ("DuplicateEmail" or "DuplicateUserName")))
            {
                await tx.RollbackAsync();
                await Audit(db, h, "registration.invalid");
                return Results.BadRequest();
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
               { SqlState: PostgresErrorCodes.UniqueViolation, TableName: "users" }) { }

        await Audit(db, h, "registration.duplicate");
        return Results.Accepted();
    }

    internal static async Task<IResult> Login(Credentials body, HttpContext h, Accounts db, UserManager<User> users)
    {
        if (!EmailValid(body.Email) || body.Password is not { Length: > 0 and <= 256 })
            return Results.Unauthorized();

        await using var tx = await db.Database.BeginTransactionAsync();
        // Serialize failed-count changes for concurrent attempts against one account.
        var user = await db.Users.FromSqlInterpolated($"""
            SELECT * FROM identity.users WHERE "NormalizedEmail"={users.NormalizeEmail(body.Email)} FOR UPDATE
            """).SingleOrDefaultAsync();
        if (user is null || await users.IsLockedOutAsync(user) || !await users.CheckPasswordAsync(user, body.Password))
        {
            if (user is not null && !await users.IsLockedOutAsync(user))
            {
                await users.AccessFailedAsync(user);
                if (await users.IsLockedOutAsync(user)) await Audit(db, h, "account.locked", user.Id);
            }
            await Audit(db, h, "login.denied", user?.Id);
            await tx.CommitAsync();
            return Results.Unauthorized();
        }

        var sid = Guid.NewGuid();
        var created = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO identity.sessions(id,user_id,stamp)
            SELECT {sid}, user_id, {user.SecurityStamp} FROM public.customers
            WHERE user_id={user.Id} AND active
            """);
        if (created == 0)
        {
            await Audit(db, h, "login.denied", user.Id);
            await tx.CommitAsync();
            return Results.Unauthorized();
        }
        await users.ResetAccessFailedCountAsync(user);
        await Audit(db, h, "login.succeeded", user.Id);
        await tx.CommitAsync();
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim("sid", sid.ToString())
        ], Scheme));
        await h.SignInAsync(Scheme, principal);
        return Results.NoContent();
    }

    internal static async Task<IResult> Sessions(HttpContext h, Accounts db)
    {
        var caller = Current(h);
        var rows = await db.Database.SqlQuery<Session>($"""
            SELECT id AS "Id",issued_at AS "IssuedAt",last_seen AS "LastSeen",id={caller.SessionId} AS "IsCurrent"
            FROM identity.sessions WHERE user_id={caller.UserId} AND revoked_at IS NULL
              AND issued_at>now()-interval '8 hours' AND last_seen>now()-interval '30 minutes'
            ORDER BY issued_at DESC
            """).ToListAsync();
        return Results.Ok(rows);
    }

    internal static Task<IResult> Logout(HttpContext h, Accounts db) => Revoke(Current(h).SessionId, h, db);

    internal static async Task<IResult> Revoke(Guid id, HttpContext h, Accounts db)
    {
        var caller = Current(h);
        await using var tx = await db.Database.BeginTransactionAsync();
        var rows = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE identity.sessions SET revoked_at=now()
            WHERE id={id} AND user_id={caller.UserId} AND revoked_at IS NULL
            """);
        var current = id == caller.SessionId;
        await Audit(db, h, rows == 0 ? "session.denied" : current ? "logout" : "session.revoked", caller.UserId);
        await tx.CommitAsync();
        if (rows == 0) return Results.NotFound();
        if (current) await h.SignOutAsync(Scheme);
        return Results.NoContent();
    }

    internal static async Task<IResult> Read(HttpContext h, Accounts db, Guid? id)
    {
        var caller = Current(h);
        var rows = await db.Database.SqlQuery<Hold>($"""
            SELECT id AS "Id",drop_id AS "DropId",price_cents AS "PriceCents",currency AS "Currency",
                state AS "State", expires_at AS "ExpiresAt"
            FROM public.customer_reservations({caller.CustomerId},{id}::uuid)
            """).ToListAsync();
        if (id is null) return Results.Ok(rows);
        if (rows.Count == 1) return Results.Ok(rows[0]);
        await Audit(db, h, "reservation.unavailable", caller.UserId);
        return Results.NotFound();
    }

    internal static async Task<IResult> Forgot(Recovery body, HttpContext h, Accounts db,
        UserManager<User> users, IWebHostEnvironment environment, IConfiguration config,
        PartitionedRateLimiter<Guid> accountLimiter)
    {
        var user = EmailValid(body.Email) ? await users.FindByEmailAsync(body.Email) : null;
        await Audit(db, h, "recovery.requested", user?.Id);
        if (user is null) return Results.Accepted();
        using var permit = accountLimiter.AttemptAcquire(user.Id);
        if (permit.IsAcquired && environment.IsDevelopment() && config.GetValue<bool>("LocalRecoveryPickup"))
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Dropline", "Recovery");
            if (!Path.IsPathFullyQualified(folder)) return Results.Accepted();
            Directory.CreateDirectory(folder);
            var token = await users.GeneratePasswordResetTokenAsync(user);
            await File.WriteAllTextAsync(Path.Combine(folder, $"{user.Id:N}.txt"), token);
        }
        return Results.Accepted();
    }

    internal static async Task<IResult> Reset(ResetRequest body, HttpContext h, Accounts db, UserManager<User> users)
    {
        if (!EmailValid(body.Email) || body.NewPassword is not { Length: >= 15 and <= 256 } ||
            body.Token is not { Length: > 0 and <= 4096 }) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = await users.FindByEmailAsync(body.Email);
        if (user is null || !(await users.ResetPasswordAsync(user, body.Token, body.NewPassword)).Succeeded)
        {
            await Audit(db, h, "recovery.denied");
            await tx.CommitAsync();
            return Results.BadRequest();
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE identity.sessions SET revoked_at=now() WHERE user_id={user.Id} AND revoked_at IS NULL
            """);
        await Audit(db, h, "password.changed", user.Id);
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
