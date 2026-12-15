using API.Common;
using API.DTOs;
using API.Models;
using API.Services.Email;
using API.Services.Sessions;
using Microsoft.AspNetCore.Identity;

namespace API.Endpoints;

/// <summary>
/// Confirming an email address and resetting a password. Asking for an email always gets the same answer, so
/// these endpoints can't be used to find out who has an account.
/// </summary>
public static class AccountEmailEndpoint
{
    private const string LinkSent = "If there is an account that needs it, an email is on its way.";
    private const string BadLink = "This link is invalid or has expired. Ask for a new one.";

    public static RouteGroupBuilder MapAccountEmailEndpoint(this WebApplication app)
    {
        var group = app.MapGroup("/api/account").WithTags("account").RequireRateLimiting(AccountEndpoint.AuthRateLimitPolicy);

        group.MapPost("/confirm-email", ConfirmEmail);
        group.MapPost("/resend-confirmation", ResendConfirmation);
        group.MapPost("/forgot-password", ForgotPassword);
        group.MapPost("/reset-password", ResetPassword);

        return group;
    }

    /// <summary>
    /// Confirms the address and signs in. Asks for the password because the link alone doesn't prove who registered:
    /// someone could sign up with another person's address and a password of their own, then wait for the owner of
    /// the inbox to click. They would share an account without knowing it.
    /// </summary>
    private static async Task<IResult> ConfirmEmail(
        ConfirmEmailDto dto, HttpContext http, UserManager<AppUser> userManager, SessionService sessions)
    {
        var user = await userManager.FindByIdAsync(dto.Id ?? string.Empty);
        var token = AccountEmails.DecodeToken(dto.Token);
        if (user is null || token is null || !await userManager.VerifyUserTokenAsync(
                user, userManager.Options.Tokens.EmailConfirmationTokenProvider, UserManager<AppUser>.ConfirmEmailTokenPurpose, token))
            return Results.BadRequest(Response<string>.Failure(BadLink));

        if (await userManager.IsLockedOutAsync(user))
            return AccountEndpoint.Unauthorized("Too many failed attempts. Try again later.");

        if (!await userManager.CheckPasswordAsync(user, dto.Password ?? string.Empty))
        {
            await userManager.AccessFailedAsync(user);
            return AccountEndpoint.Unauthorized("Wrong password. Use the one you signed up with.");
        }

        if (!(await userManager.ConfirmEmailAsync(user, token)).Succeeded)
            return Results.BadRequest(Response<string>.Failure(BadLink));

        await userManager.ResetAccessFailedCountAsync(user);
        await sessions.SignInAsync(http, user);
        return Results.Ok(Response<UserDto>.Success(UserDto.From(user), "Email confirmed."));
    }

    private static async Task<IResult> ResendConfirmation(
        AccountEmailRequestDto dto, UserManager<AppUser> userManager, AccountEmails emails)
    {
        var user = await AccountEndpoint.FindByIdentifierAsync(userManager, dto.Identifier);
        if (user is { EmailConfirmed: false }) await emails.SendConfirmationAsync(user);
        return Results.Ok(Response<string>.Success(string.Empty, LinkSent));
    }

    private static async Task<IResult> ForgotPassword(
        AccountEmailRequestDto dto, UserManager<AppUser> userManager, AccountEmails emails)
    {
        var user = await AccountEndpoint.FindByIdentifierAsync(userManager, dto.Identifier);
        if (user is not null) await emails.SendPasswordResetAsync(user);
        return Results.Ok(Response<string>.Success(string.Empty, LinkSent));
    }

    /// <summary>Sets a new password and signs out every device, including whoever may have known the old one.</summary>
    private static async Task<IResult> ResetPassword(
        ResetPasswordDto dto, UserManager<AppUser> userManager, SessionService sessions, AccountEmails emails, ILoggerFactory loggerFactory)
    {
        var user = await userManager.FindByIdAsync(dto.Id ?? string.Empty);
        var token = AccountEmails.DecodeToken(dto.Token);
        if (user is null || token is null)
            return Results.BadRequest(Response<string>.Failure(BadLink));

        var result = await userManager.ResetPasswordAsync(user, token, dto.NewPassword ?? string.Empty);
        if (!result.Succeeded)
        {
            var badToken = result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken));
            return Results.BadRequest(Response<string>.Failure(
                badToken ? BadLink : AccountEndpoint.Describe(result)));
        }

        // Opening the link proved they own the address, and they shouldn't stay locked out by failed guesses.
        user.EmailConfirmed = true;
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        await userManager.UpdateAsync(user);

        await sessions.EndAllSessionsAsync(user.Id);
        emails.SendPasswordChanged(user);

        loggerFactory.CreateLogger(nameof(AccountEmailEndpoint)).LogInformation("User {UserId} reset their password", user.Id);
        return Results.Ok(Response<string>.Success(string.Empty, "Password changed. You can log in now."));
    }
}
