using System.ComponentModel.DataAnnotations;
using System.Text;

namespace API.Configuration;

/// <summary>JWT settings, bound from the "Jwt" section (env: Jwt__SecretKey, Jwt__Issuer, ...).</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>HMAC-SHA256 signing key. Must come from the environment or user-secrets, never from appsettings.json.</summary>
    [Required]
    public string SecretKey { get; set; } = string.Empty;

    [Required]
    public string Issuer { get; set; } = "webrtc-signalr-api";

    [Required]
    public string Audience { get; set; } = "webrtc-signalr-client";

    [Range(5, 10080)]
    public int ExpiryMinutes { get; set; } = 1440;

    public byte[] GetSigningKeyBytes() => Encoding.UTF8.GetBytes(SecretKey);

    /// <summary>Rejects keys that are too short for HS256 or still contain the placeholder from .env.example.</summary>
    public static bool HasUsableKey(JwtOptions o) =>
        Encoding.UTF8.GetByteCount(o.SecretKey) >= 32 &&
        !o.SecretKey.Contains("change-me", StringComparison.OrdinalIgnoreCase);
}
