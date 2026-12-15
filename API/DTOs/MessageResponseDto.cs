namespace API.DTOs;

/// <summary>A message as one of its two participants may see it. To the sender, <c>IsRead</c> means "a read receipt was sent".</summary>
public sealed record MessageResponseDto(
    int Id, Guid ClientMessageId, string SenderId, string ReceiverId, string Content, DateTime CreatedDate, bool IsRead);
