using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using API.Common;
using API.Configuration;
using API.DTOs;
using API.Extensions;
using API.Models;
using API.Services.Sessions;
using API.Services.Storage;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace API.Endpoints;

public static partial class AccountEndpoint
{
    public const string AuthRateLimitPolicy = "auth";

    // Same message for "no such user" and "wrong password", so the endpoint can't be used to discover accounts.
    private const string InvalidCredentials = "Invalid username/email or password.";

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

    /// <summary>Creates an account and signs it in.</summary>
    private static async Task<IResult> Register(
        HttpContext http,
        UserManager<AppUser> userManager,
        SessionService sessions,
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

        if (await userManager.FindByEmailAsync(email) is not null)
            return Results.BadRequest(Response<string>.Failure("User with this email already exists."));

        if (await userManager.FindByNameAsync(username) is not null)
            return Results.BadRequest(Response<string>.Failure("Username is already taken."));

        string? picturePath = null;
        if (profileImage is not null)
        {
            if (profileImage.Length == 0 || profileImage.Length > ImageUpload.MaxBytes)
                return Results.BadRequest(Response<string>.Failure("Profile image must be between 1 byte and 2 MB."));

            await using var stream = profileImage.OpenReadStream();
            var extension = await ImageUpload.DetectExtensionAsync(stream, http.RequestAborted);
            if (extension is null)
                return Results.BadRequest(Response<string>.Failure("Profile image must be a JPEG, PNG or WebP file."));

            picturePath = await storage.SaveAsync(stream, extension, http.RequestAborted);
        }

        var user = new AppUser
        {
            Email = email,
            UserName = username,
            ProfileImage = picturePath,
        };

        // Identity validates email format/uniqueness and the password policy.
        var result = await userManager.CreateAsync(user, password ?? string.Empty);
        if (!result.Succeeded)
        {
            return Results.BadRequest(Response<string>.Failure(string.Join(" ", result.Errors.Select(e => e.Description))));
        }

        logger.LogInformation("User {UserId} registered", user.Id);
        await sessions.SignInAsync(http, user);
        return Results.Ok(Response<UserDto>.Success(UserDto.From(user), "Account created."));
    }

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

        var identifier = dto.Identifier.Trim();
        var user = await userManager.FindByEmailAsync(identifier) ?? await userManager.FindByNameAsync(identifier);
        if (user is null)
        {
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

    private static IResult Unauthorized(string error) =>
        Results.Json(Response<string>.Failure(error), statusCode: StatusCodes.Status401Unauthorized);
}
