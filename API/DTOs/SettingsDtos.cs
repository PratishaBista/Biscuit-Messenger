namespace API.DTOs;

/// <summary><paramref name="RelayAvailable"/>: whether this server has a TURN relay, without which the IP can't be hidden.</summary>
public sealed record SettingsDto(bool HideIpInCalls, bool RelayAvailable);

public sealed record UpdateSettingsDto(bool HideIpInCalls);

public sealed record ChangePasswordDto(string CurrentPassword, string NewPassword);

/// <summary>What the registration form needs to know before anyone is signed in.</summary>
public sealed record RegistrationInfoDto(bool InviteRequired);
