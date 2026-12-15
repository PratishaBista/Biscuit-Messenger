using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using API.Common;
using API.Configuration;
using API.Data;
using API.DTOs;
using API.Extensions;
using API.Models;
using API.Services.Email;
using API.Services.Sessions;
using API.Services.Storage;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace API.Endpoints;

public static partial class AccountEndpoint
{
    public const string AuthRateLimitPolicy = "auth";

    // Same message for "no such user" and "wrong password", so the endpoint can't be used to discover accounts.
    private const string InvalidCredentials = "Invalid username/email or password.";

    private const string CheckInbox = "Check your inbox to finish signing up.";
    private const string TryAgain = "That didn't go through. Please try again.";
    private const int MaxEmailLength = 254;

    // Checked when there is no such user, so that answer takes as long as a wrong password.
    private static readonly string UnknownUserHash =
        new PasswordHasher<AppUser>().HashPassword(new AppUser(), Guid.NewGuid().ToString());

    [GeneratedRegex("^[a-zA-Z0-9._-]{3,30}$")]
    private static partial Regex UserNamePattern();

    public static RouteGroupBuilder MapAccountEndpoint(this WebApplication app)
    {
        var group = app.MapGroup("/api/account").WithTags("account");

        group.MapGet("/registration", (IOptions<RegistrationOptions> registration) =>
            Response<RegistrationInfoDto>.Success(new RegistrationInfoDto(registration.Value.InviteRequired)));

        group.MapPost("/register", Register)
            .DisableAntiforgery() // CSRF is handled for every endpoint by OriginCheckMiddleware.
            .WithMetadata(new RequestSizeLimitAttribute(3 * 1024 * 1024)) // 2 MB image + form fields
            .RequireRateLimiting(AuthRateLimitPolicy);

        group.MapPost("/login", Login)
            .RequireRateLimiting(AuthRateLimitPolicy);

        group.MapPost("/logout", Logout)
            .RequireAuthorization();

        group.MapGet("/me", Me)
            .RequireAuthorization();

        return group;
    }

    /// <summary>
    /// Creates an account that can be used once its email is confirmed. An address that already has an account gets
    /// the same answer and a different email, so only its owner finds out. (Whether a username is taken does show.)
    /// Unconfirmed accounts reserve nothing: registering again replaces them, so nobody can sit on someone else's
    /// address.
    /// </summary>
    private static async Task<IResult> Register(
        HttpContext http,
        AppDbContext db,
        UserManager<AppUser> userManager,
        AccountEmails emails,
        IFileStorage storage,
        IOptions<RegistrationOptions> registration,
        ILoggerFactory loggerFactory,
        [FromForm] string email,
        [FromForm] string password,
        [FromForm] string username,
        [FromForm] string? inviteCode,
        IFormFile? profileImage)
    {
        var logger = loggerFactory.CreateLogger(nameof(AccountEndpoint));
        username = username?.Trim() ?? string.Empty;
        email = email?.Trim() ?? string.Empty;

        // First, so without a code the messages below can't be used to look up names and emails.
        if (registration.Value.InviteRequired && !IsSameCode(inviteCode, registration.Value.InviteCode))
            return Results.BadRequest(Response<string>.Failure("That invite code isn't valid."));

        if (!UserNamePattern().IsMatch(username))
            return Results.BadRequest(Response<string>.Failure("Username must be 3–30 characters: letters, digits, '.', '_' or '-'."));

        if (email.Length > MaxEmailLength || !new EmailAddressAttribute().IsValid(email))
            return Results.BadRequest(Response<string>.Failure("Enter a valid email address."));

        // Before looking at the email, so a weak password gets the same answer for every address.
        foreach (var validator in userManager.PasswordValidators)
        {
            var valid = await validator.ValidateAsync(userManager, new AppUser { UserName = username, Email = email }, password);
            if (!valid.Succeeded) return Results.BadRequest(Response<string>.Failure(Describe(valid)));
        }

        var sameName = await userManager.FindByNameAsync(username);
        if (sameName is { EmailConfirmed: true })
            return Results.BadRequest(Response<string>.Failure("Username is already taken."));

        string? extension = null;
        if (profileImage is not null)
        {
            if (profileImage.Length == 0 || profileImage.Length > ImageUpload.MaxBytes)
                return Results.BadRequest(Response<string>.Failure("Profile image must be between 1 byte and 2 MB."));

            await using var stream = profileImage.OpenReadStream();
            extension = await ImageUpload.DetectExtensionAsync(stream, http.RequestAborted);
            if (extension is null)
                return Results.BadRequest(Response<string>.Failure("Profile image must be a JPEG, PNG or WebP file."));
        }

        var sameEmail = await userManager.FindByEmailAsync(email);
        if (sameEmail is { EmailConfirmed: true })
        {
            userManager.PasswordHasher.HashPassword(sameEmail, password); // takes as long as creating an account
            emails.SendAlreadyRegistered(sameEmail);
            return Results.Ok(Response<string>.Success(string.Empty, CheckInbox));
        }

        string? picturePath = null;
        if (extension is not null)
        {
            await using var stream = profileImage!.OpenReadStream();
            picturePath = await storage.SaveAsync(stream, extension, http.RequestAborted);
        }

        var user = new AppUser
        {
            Email = email,
            UserName = username,
            ProfileImage = picturePath,
        };

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            foreach (var pending in new[] { sameName, sameEmail }.OfType<AppUser>().DistinctBy(u => u.Id))
            {
                // Fails if it was confirmed in the meantime.
                if (!(await userManager.DeleteAsync(pending)).Succeeded) return Conflict();
            }

            var result = await userManager.CreateAsync(user, password);
            if (!result.Succeeded) return Results.BadRequest(Response<string>.Failure(Describe(result)));
            await transaction.CommitAsync();
        }
        catch (DbUpdateException)
        {
            return Conflict(); // the same name or email was registered at the same moment
        }

        logger.LogInformation("User {UserId} registered", user.Id);
        await emails.SendConfirmationAsync(user);
        return Results.Ok(Response<string>.Success(string.Empty, CheckInbox));
    }

    public static string Describe(IdentityResult result) => string.Join(" ", result.Errors.Select(e => e.Description));

    /// <summary>Finds a user by email address or username.</summary>
    public static async Task<AppUser?> FindByIdentifierAsync(UserManager<AppUser> userManager, string? identifier)
    {
        identifier = identifier?.Trim();
        if (string.IsNullOrEmpty(identifier)) return null;
        return await userManager.FindByEmailAsync(identifier) ?? await userManager.FindByNameAsync(identifier);
    }

    private static IResult Conflict() =>
        Results.Json(Response<string>.Failure(TryAgain), statusCode: StatusCodes.Status409Conflict);

    /// <summary>Compares in constant time, so response times don't reveal how much of a guess was right.</summary>
    private static bool IsSameCode(string? given, string expected) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(given?.Trim() ?? string.Empty)),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected.Trim())));

    private static async Task<IResult> Login(
        LoginDto dto,
        HttpContext http,
        UserManager<AppUser> userManager,
        SessionService sessions,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger(nameof(AccountEndpoint));

        if (string.IsNullOrWhiteSpace(dto.Identifier) || string.IsNullOrEmpty(dto.Password))
            return Results.BadRequest(Response<string>.Failure(InvalidCredentials));

        var user = await FindByIdentifierAsync(userManager, dto.Identifier);
        if (user is null)
        {
            userManager.PasswordHasher.VerifyHashedPassword(new AppUser(), UnknownUserHash, dto.Password);
            logger.LogInformation("Login failed: unknown identifier");
            return Unauthorized(InvalidCredentials);
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            logger.LogWarning("Login rejected: user {UserId} is locked out", user.Id);
            return Unauthorized("Too many failed attempts. Try again later.");
        }

        if (!await userManager.CheckPasswordAsync(user, dto.Password))
        {
            await userManager.AccessFailedAsync(user); // counts towards lockout
            logger.LogInformation("Login failed: bad password for user {UserId}", user.Id);
            return Unauthorized(InvalidCredentials);
        }

        await userManager.ResetAccessFailedCountAsync(user);

        // Only after the right password, so it tells strangers nothing.
        if (!user.EmailConfirmed)
            return Results.Json(Response<string>.Failure("Confirm your email address first. The link is in your inbox."),
                statusCode: StatusCodes.Status403Forbidden);

        await sessions.SignInAsync(http, user);
        return Results.Ok(Response<UserDto>.Success(UserDto.From(user), "Login successful"));
    }

    /// <summary>Ends this session on the server and closes its open hub connections. Other devices stay signed in.</summary>
    private static async Task<IResult> Logout(HttpContext http, SessionService sessions)
    {
        await sessions.SignOutAsync(http);
        return Results.Ok(Response<string>.Success(string.Empty, "Logged out."));
    }

    private static async Task<IResult> Me(HttpContext http, UserManager<AppUser> userManager)
    {
        var user = await userManager.FindByIdAsync(http.User.GetUserId());
        if (user is null)
        {
            // Deleted between the session check and here.
            return Unauthorized("Account not found.");
        }

        return Results.Ok(Response<UserDto>.Success(UserDto.From(user)));
    }

    public static IResult Unauthorized(string error) =>
        Results.Json(Response<string>.Failure(error), statusCode: StatusCodes.Status401Unauthorized);
}
