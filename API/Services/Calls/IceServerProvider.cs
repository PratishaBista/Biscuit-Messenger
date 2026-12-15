using System.Security.Cryptography;
using System.Text;
using API.Configuration;
using API.DTOs;
using Microsoft.Extensions.Options;

namespace API.Services.Calls;

/// <summary>
/// ICE servers for one user. TURN credentials follow coturn's TURN REST API scheme (use-auth-secret):
/// username = "&lt;expiry unix time&gt;:&lt;user id&gt;", credential = base64(HMAC-SHA1(secret, username)).
/// They expire on their own, so a leaked credential is only useful for a short time, and the shared secret
/// never leaves the server.
/// </summary>
public sealed class IceServerProvider(IOptions<WebRtcOptions> options, TimeProvider clock)
{
    public bool RelayAvailable => options.Value.GetTurnUrls().Length > 0;

    /// <param name="userId">Embedded in the TURN credentials.</param>
    /// <param name="relayOnly">Leaves out STUN, whose only job is to discover the public IP address.</param>
    public IReadOnlyList<IceServerDto> GetFor(string userId, bool relayOnly = false)
    {
        var o = options.Value;
        var servers = new List<IceServerDto>();

        var stun = o.GetStunUrls();
        if (stun.Length > 0 && !relayOnly)
        {
            servers.Add(new IceServerDto(stun, null, null));
        }

        var turn = o.GetTurnUrls();
        if (turn.Length > 0)
        {
            var expires = clock.GetUtcNow().AddMinutes(o.TurnCredentialLifetimeMinutes).ToUnixTimeSeconds();
            var username = $"{expires}:{userId}";
            var credential = Convert.ToBase64String(
                HMACSHA1.HashData(Encoding.UTF8.GetBytes(o.TurnSecret), Encoding.UTF8.GetBytes(username)));
            servers.Add(new IceServerDto(turn, username, credential));
        }

        return servers;
    }
}
