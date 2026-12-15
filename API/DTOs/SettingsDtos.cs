namespace API.DTOs;

/// <summary><paramref name="RelayAvailable"/>: whether this server has a TURN relay, without which the IP can't be hidden.</summary>
public sealed record SettingsDto(bool HideIpInCalls, bool ShowOnlineStatus, bool SendReadReceipts, bool RelayAvailable);

/// <summary>Only what is given changes, so two open tabs can't undo each other's settings.</summary>
public sealed record UpdateSettingsDto(bool? HideIpInCalls = null, bool? ShowOnlineStatus = null, bool? SendReadReceipts = null);

public sealed record ChangePasswordDto(string CurrentPassword, string NewPassword);

/// <summary>What the registration form needs to know before anyone is signed in.</summary>
public sealed record RegistrationInfoDto(bool InviteRequired);
