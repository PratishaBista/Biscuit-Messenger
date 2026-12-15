using API.Models;

namespace API.DTOs;

/// <summary>Public user shape. Never serialise <see cref="AppUser"/> itself: it carries the password hash and security stamps.</summary>
public sealed record UserDto(string Id, string UserName, string? FullName, string? Email, string? ProfileImage)
{
    /// <summary>Image paths are site-relative: the frontend and the API share one origin.</summary>
    public static UserDto From(AppUser user) =>
        new(user.Id, user.UserName!, user.FullName, user.Email, user.ProfileImage);
}
