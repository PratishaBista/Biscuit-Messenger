namespace API.DTOs;

/// <summary>
/// One page of a conversation, oldest → newest. <see cref="NextCursor"/> fetches the page of older
/// messages before this one; it is null when there are no older messages (ADR-0005).
/// </summary>
public sealed record MessagePageDto(IReadOnlyList<MessageResponseDto> Items, string? NextCursor);
