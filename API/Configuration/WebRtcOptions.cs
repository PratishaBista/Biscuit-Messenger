using System.ComponentModel.DataAnnotations;
using System.Text;

namespace API.Configuration;

/// <summary>
/// ICE servers handed to call participants, bound from "WebRtc" (env: WebRtc__StunUrls, WebRtc__TurnUrls,
/// WebRtc__TurnSecret). URL lists are comma-separated. TURN is optional: without it, calls only connect when
/// both peers can reach each other directly or through STUN, which fails behind symmetric NATs.
/// </summary>
public sealed class WebRtcOptions
{
    public const string SectionName = "WebRtc";

    public string StunUrls { get; set; } = "stun:stun.l.google.com:19302";

    /// <summary>e.g. "turn:turn.example.com:3478?transport=udp,turn:turn.example.com:3478?transport=tcp".</summary>
    public string TurnUrls { get; set; } = string.Empty;

    /// <summary>coturn's static-auth-secret (TURN REST API). Never sent to clients; only derived credentials are.</summary>
    public string TurnSecret { get; set; } = string.Empty;

    [Range(5, 1440)]
    public int TurnCredentialLifetimeMinutes { get; set; } = 60;

    public string[] GetStunUrls() => Split(StunUrls);
    public string[] GetTurnUrls() => Split(TurnUrls);

    /// <summary>TURN URLs need a real secret: at least 32 bytes and not the .env.example placeholder.</summary>
    public static bool HasUsableTurnSecret(WebRtcOptions o) =>
        o.GetTurnUrls().Length == 0 ||
        (Encoding.UTF8.GetByteCount(o.TurnSecret) >= 32 && !o.TurnSecret.Contains("change-me", StringComparison.OrdinalIgnoreCase));

    private static string[] Split(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
