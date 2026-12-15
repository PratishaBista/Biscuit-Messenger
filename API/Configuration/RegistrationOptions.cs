namespace API.Configuration;

/// <summary>Who may create an account, bound from "Registration" (env: Registration__InviteCode).</summary>
public sealed class RegistrationOptions
{
    public const string SectionName = "Registration";
    public const int MinInviteCodeLength = 8;

    /// <summary>When set, registering requires this code. Empty means anyone can register.</summary>
    public string InviteCode { get; set; } = string.Empty;

    public bool InviteRequired => InviteCode.Length > 0;

    public static bool HasUsableInviteCode(RegistrationOptions o) =>
        !o.InviteRequired ||
        (o.InviteCode.Trim().Length >= MinInviteCodeLength && !o.InviteCode.Contains("change-me", StringComparison.OrdinalIgnoreCase));
}
