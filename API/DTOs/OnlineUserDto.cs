namespace API.DTOs;

/// <summary>A contact as seen by one specific user (the unread count is relative to the requesting user).</summary>
public sealed record OnlineUserDto(string Id, string UserName, string? FullName, string? ProfilePicture, bool IsOnline, int UnreadCount);
