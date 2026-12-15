using API.Common;
using API.Data;
using API.DTOs;
using API.Extensions;
using API.Models;
using API.Services.Calls;
using API.Services.Email;
using API.Services.Presence;
using API.Services.Sessions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace API.Endpoints;

/// <summary>What signed-in users can change about their own account.</summary>
public static class SettingsEndpoint
{
    public static RouteGroupBuilder MapSettingsEndpoint(this WebApplication app)
    {
        var group = app.MapGroup("/api/settings").WithTags("settings").RequireAuthorization();

        group.MapGet("/", Get);
        group.MapPatch("/", Update);
        group.MapPost("/password", ChangePassword).RequireRateLimiting(AccountEndpoint.AuthRateLimitPolicy);
        group.MapPost("/logout-others", LogoutOthers);

        return group;
    }

    private static async Task<IResult> Get(HttpContext http, UserManager<AppUser> userManager, IceServerProvider iceServers)
    {
        var user = await userManager.FindByIdAsync(http.User.GetUserId());
        return user is null ? Results.Unauthorized() : Settings(user, iceServers);
    }

    private static async Task<IResult> Update(
        UpdateSettingsDto dto, HttpContext http, AppDbContext db, IceServerProvider iceServers, PresenceAnnouncer announcer)
    {
        if (dto.HideIpInCalls == true && !iceServers.RelayAvailable)
            return Results.BadRequest(Response<string>.Failure("This server has no call relay, so it can't hide your IP address."));

        var me = http.User.GetUserId();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == me);
        if (user is null) return Results.Unauthorized();

        var statusChanged = dto.ShowOnlineStatus is { } show && show != user.ShowOnlineStatus;
        user.HideIpInCalls = dto.HideIpInCalls ?? user.HideIpInCalls;
        user.ShowOnlineStatus = dto.ShowOnlineStatus ?? user.ShowOnlineStatus;
        user.SendReadReceipts = dto.SendReadReceipts ?? user.SendReadReceipts;
        await db.SaveChangesAsync();

        if (statusChanged) await announcer.OnSettingChangedAsync(me, user.ShowOnlineStatus);
        return Settings(user, iceServers);
    }

    private static IResult Settings(AppUser user, IceServerProvider iceServers) =>
        Results.Ok(Response<SettingsDto>.Success(
            new SettingsDto(user.HideIpInCalls, user.ShowOnlineStatus, user.SendReadReceipts, iceServers.RelayAvailable)));

    /// <summary>Needs the current password, so an unlocked computer isn't enough. Signs out every other device.</summary>
    private static async Task<IResult> ChangePassword(
        ChangePasswordDto dto, HttpContext http, UserManager<AppUser> userManager, SessionService sessions,
        AccountEmails emails, ILoggerFactory loggerFactory)
    {
        var user = await userManager.FindByIdAsync(http.User.GetUserId());
        if (user is null) return Results.Unauthorized();

        var result = await userManager.ChangePasswordAsync(user, dto.CurrentPassword ?? string.Empty, dto.NewPassword ?? string.Empty);
        if (!result.Succeeded)
        {
            var wrongPassword = result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.PasswordMismatch));
            return Results.BadRequest(Response<string>.Failure(
                wrongPassword ? "Your current password is wrong." : AccountEndpoint.Describe(result)));
        }

        await sessions.EndOtherSessionsAsync(http);
        emails.SendPasswordChanged(user);
        loggerFactory.CreateLogger(nameof(SettingsEndpoint)).LogInformation("User {UserId} changed their password", user.Id);
        return Results.Ok(Response<string>.Success(string.Empty, "Password changed."));
    }

    private static async Task<IResult> LogoutOthers(HttpContext http, SessionService sessions)
    {
        await sessions.EndOtherSessionsAsync(http);
        return Results.Ok(Response<string>.Success(string.Empty, "Other devices logged out."));
    }
}
