namespace API.DTOs;

/// <summary><paramref name="Identifier"/> is an email address or a username.</summary>
public sealed record AccountEmailRequestDto(string Identifier);

public sealed record ConfirmEmailDto(string Id, string Token, string Password);

public sealed record ResetPasswordDto(string Id, string Token, string NewPassword);
