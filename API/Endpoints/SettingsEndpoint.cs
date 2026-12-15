using API.Common;
using API.Data;
using API.DTOs;
using API.Extensions;
using API.Models;
using API.Services.Calls;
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
        group.MapPut("/", Update);
        group.MapPost("/password", ChangePassword).RequireRateLimiting(AccountEndpoint.AuthRateLimitPolicy);
        group.MapPost("/logout-others", LogoutOthers);

        return group;
    }

    private static async Task<IResult> Get(HttpContext http, AppDbContext db, IceServerProvider iceServers)
    {
        var me = http.User.GetUserId();
        var hideIp = await db.Users.Where(u => u.Id == me).Select(u => u.HideIpInCalls).FirstOrDefaultAsync();
        return Results.Ok(Response<SettingsDto>.Success(new SettingsDto(hideIp, iceServers.RelayAvailable)));
    }

    private static async Task<IResult> Update(UpdateSettingsDto dto, HttpContext http, AppDbContext db, IceServerProvider iceServers)
    {
        if (dto.HideIpInCalls && !iceServers.RelayAvailable)
            return Results.BadRequest(Response<string>.Failure("This server has no call relay, so it can't hide your IP address."));

        var me = http.User.GetUserId();
        await db.Users.Where(u => u.Id == me).ExecuteUpdateAsync(s => s.SetProperty(u => u.HideIpInCalls, dto.HideIpInCalls));
        return Results.Ok(Response<SettingsDto>.Success(new SettingsDto(dto.HideIpInCalls, iceServers.RelayAvailable)));
    }

    /// <summary>Needs the current password, so an unlocked computer isn't enough. Signs out every other device.</summary>
    private static async Task<IResult> ChangePassword(
        ChangePasswordDto dto, HttpContext http, UserManager<AppUser> userManager, SessionService sessions, ILoggerFactory loggerFactory)
    {
        var user = await userManager.FindByIdAsync(http.User.GetUserId());
        if (user is null) return Results.Unauthorized();

        var result = await userManager.ChangePasswordAsync(user, dto.CurrentPassword ?? string.Empty, dto.NewPassword ?? string.Empty);
        if (!result.Succeeded)
        {
            var wrongPassword = result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.PasswordMismatch));
            return Results.BadRequest(Response<string>.Failure(
                wrongPassword ? "Your current password is wrong." : string.Join(" ", result.Errors.Select(e => e.Description))));
        }

        await sessions.EndOtherSessionsAsync(http);
        loggerFactory.CreateLogger(nameof(SettingsEndpoint)).LogInformation("User {UserId} changed their password", user.Id);
        return Results.Ok(Response<string>.Success(string.Empty, "Password changed."));
    }

    private static async Task<IResult> LogoutOthers(HttpContext http, SessionService sessions)
    {
        await sessions.EndOtherSessionsAsync(http);
        return Results.Ok(Response<string>.Success(string.Empty, "Other devices logged out."));
    }
}
