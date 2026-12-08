namespace API.DTOs;

/// <summary>What a client may send. Sender, timestamps and read state are always set by the server.</summary>
public sealed record MessageRequestDto(string ReceiverId, string Content);
