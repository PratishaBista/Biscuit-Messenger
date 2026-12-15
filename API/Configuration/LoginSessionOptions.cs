using System.ComponentModel.DataAnnotations;

namespace API.Configuration;

/// <summary>Login session settings, bound from "Session" (env: Session__LifetimeDays, Session__KeysPath).</summary>
public sealed class LoginSessionOptions
{
    public const string SectionName = "Session";

    /// <summary>Sessions end this long after login, however active the user is.</summary>
    [Range(1, 90)]
    public int LifetimeDays { get; set; } = 7;

    /// <summary>
    /// Directory for the keys that encrypt the session cookie. Must be a persistent volume in containers:
    /// losing the keys logs everyone out. Empty uses the platform default, which is fine for local runs.
    /// </summary>
    public string KeysPath { get; set; } = string.Empty;
}
