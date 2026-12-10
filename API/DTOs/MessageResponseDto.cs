using API.Models;

namespace API.DTOs;

public sealed record MessageResponseDto(
    int Id, Guid ClientMessageId, string SenderId, string ReceiverId, string Content, DateTime CreatedDate, bool IsRead)
{
    public static MessageResponseDto From(Message m) =>
        new(m.Id, m.ClientMessageId, m.SenderId, m.ReceiverId, m.Content, m.CreatedDate, m.IsRead);
}
