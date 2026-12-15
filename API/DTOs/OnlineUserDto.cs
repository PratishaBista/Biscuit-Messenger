namespace API.DTOs;

/// <summary>Another user as seen by one specific user (everything after the picture is relative to the requesting user).
/// <c>IsOnline</c> is null when the requesting user hides their own status, and so may not see anyone's.
/// <c>IsBlocked</c> only means "blocked by you". Being blocked by them is never revealed: they just look offline.</summary>
public sealed record OnlineUserDto(string Id, string UserName, string? ProfilePicture, bool? IsOnline, int UnreadCount, bool IsBlocked);
