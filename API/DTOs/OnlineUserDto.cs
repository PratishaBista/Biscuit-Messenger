namespace API.DTOs;

/// <summary>Another user as seen by one specific user (the unread count is relative to the requesting user).</summary>
public sealed record OnlineUserDto(string Id, string UserName, string? ProfilePicture, bool IsOnline, int UnreadCount);
