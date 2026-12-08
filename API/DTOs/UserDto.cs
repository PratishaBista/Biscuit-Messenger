using API.Models;

namespace API.DTOs;

/// <summary>Public user shape. Never serialise <see cref="AppUser"/> itself: it carries the password hash and security stamps.</summary>
public sealed record UserDto(string Id, string UserName, string? FullName, string? Email, string? ProfileImage)
{
    /// <param name="publicBaseUrl">Scheme and host the API is reached on, used to make the image path absolute.</param>
    public static UserDto From(AppUser user, string publicBaseUrl) =>
        new(user.Id, user.UserName!, user.FullName, user.Email, ToAbsoluteUrl(user.ProfileImage, publicBaseUrl));

    public static string? ToAbsoluteUrl(string? path, string publicBaseUrl) =>
        string.IsNullOrEmpty(path) ? null : $"{publicBaseUrl.TrimEnd('/')}{path}";
}
