using System.Text;
using API.Configuration;
using API.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace API.Services.Email;

/// <summary>The emails about someone's account, and the links in them.</summary>
public sealed class AccountEmails(
    UserManager<AppUser> userManager, EmailQueue queue, EmailAddressLimiter limiter,
    IOptions<FrontendOptions> frontend, ILogger<AccountEmails> logger)
{
    // From configuration, never from the request's Host header: a forged one would put an attacker's site in the link.
    private readonly string _site = frontend.Value.GetOrigins()[0].TrimEnd('/');

    public async Task SendConfirmationAsync(AppUser user)
    {
        var link = Link("confirm-email", user, await userManager.GenerateEmailConfirmationTokenAsync(user));
        Send(user, "Confirm your email for Biscuit", $"""
            Hi {user.UserName},

            Open this link to confirm your email address and finish signing up:

            {link}

            It works for 24 hours. If you didn't sign up for Biscuit, ignore this email.
            """);
    }

    /// <summary>Someone tried to register with an address that already has an account. Only its owner finds out.</summary>
    public void SendAlreadyRegistered(AppUser user) =>
        Send(user, "You already have a Biscuit account", $"""
            Hi {user.UserName},

            Someone just tried to sign up with this email address, but it already has an account: {user.UserName}.

            If that was you, log in here: {_site}/login
            Forgot your password? {_site}/forgot-password

            If it wasn't you, there is nothing to do.
            """);

    public async Task SendPasswordResetAsync(AppUser user)
    {
        var link = Link("reset-password", user, await userManager.GeneratePasswordResetTokenAsync(user));
        Send(user, "Reset your Biscuit password", $"""
            Hi {user.UserName},

            Open this link to choose a new password:

            {link}

            It works once, for 1 hour. If you didn't ask for this, ignore this email: your password hasn't changed.
            """);
    }

    public void SendPasswordChanged(AppUser user) =>
        // Not limited: the owner must always hear about this one, and it can't be triggered by strangers.
        queue.Enqueue(new EmailMessage(user.Email!, "Your Biscuit password was changed", $"""
            Hi {user.UserName},

            Your password was just changed, and your other devices were logged out.

            If this wasn't you, reset your password right away: {_site}/forgot-password
            """));

    private void Send(AppUser user, string subject, string body)
    {
        if (limiter.TryAcquire(user.Email!)) queue.Enqueue(new EmailMessage(user.Email!, subject, body));
        else logger.LogWarning("Too many emails for user {UserId}; \"{Subject}\" was not sent", user.Id, subject);
    }

    /// <summary>The part after # stays in the browser, so the token never shows up in server or proxy logs.</summary>
    private string Link(string page, AppUser user, string token) =>
        $"{_site}/{page}#id={Uri.EscapeDataString(user.Id)}&token={WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token))}";

    /// <summary>Undoes the encoding in <see cref="Link"/>. Null if it isn't valid.</summary>
    public static string? DecodeToken(string? token)
    {
        try
        {
            return string.IsNullOrEmpty(token) ? null : Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
