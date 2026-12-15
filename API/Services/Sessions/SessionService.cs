using System.Security.Claims;
using API.Configuration;
using API.Data;
using API.Extensions;
using API.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace API.Services.Sessions;

/// <summary>Login sessions: a row per login, referred to by an encrypted HttpOnly cookie (ADR-0007).</summary>
public sealed class SessionService(
    AppDbContext db, SessionConnections connections, IOptions<LoginSessionOptions> options, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Starts a new session and sets its cookie. Any session the browser already had is ended.</summary>
    public async Task SignInAsync(HttpContext http, AppUser user)
    {
        if (http.User.FindSessionId() is { } previous) await RevokeAsync(previous);

        await db.Sessions.Where(s => s.UserId == user.Id && s.ExpiresDate <= Now).ExecuteDeleteAsync();

        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            CreatedDate = Now,
            ExpiresDate = Now.AddDays(options.Value.LifetimeDays),
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.UserName!),
            new Claim(ClaimsPrincipalExtensions.SessionIdClaim, session.Id.ToString()),
        ], CookieAuthenticationDefaults.AuthenticationScheme);

        await http.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties
        {
            IsPersistent = true,
            IssuedUtc = new DateTimeOffset(session.CreatedDate),
            ExpiresUtc = new DateTimeOffset(session.ExpiresDate),
        });
    }

    public async Task SignOutAsync(HttpContext http)
    {
        if (http.User.FindSessionId() is { } id) await RevokeAsync(id);
        await http.SignOutAsync();
    }

    /// <summary>Signs the user out everywhere except in this browser.</summary>
    public async Task EndOtherSessionsAsync(HttpContext http)
    {
        var userId = http.User.GetUserId();
        var current = http.User.FindSessionId();
        var others = await db.Sessions.Where(s => s.UserId == userId && s.Id != current).Select(s => s.Id).ToListAsync();
        foreach (var id in others) await RevokeAsync(id);
    }

    /// <summary>Signs the user out everywhere.</summary>
    public async Task EndAllSessionsAsync(string userId)
    {
        var all = await db.Sessions.Where(s => s.UserId == userId).Select(s => s.Id).ToListAsync();
        foreach (var id in all) await RevokeAsync(id);
    }

    public Task<bool> IsActiveAsync(Guid sessionId) =>
        db.Sessions.AnyAsync(s => s.Id == sessionId && s.ExpiresDate > Now);

    private async Task RevokeAsync(Guid sessionId)
    {
        // Delete first: a connection opening right now re-checks the row after registering itself, so it is
        // either closed below or rejects itself.
        await db.Sessions.Where(s => s.Id == sessionId).ExecuteDeleteAsync();
        connections.CloseAll(sessionId);
    }
}
