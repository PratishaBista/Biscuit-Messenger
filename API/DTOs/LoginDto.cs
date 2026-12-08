namespace API.DTOs;

/// <summary>Login request. <see cref="Identifier"/> may be an email address or a username.</summary>
public sealed record LoginDto(string Identifier, string Password);
