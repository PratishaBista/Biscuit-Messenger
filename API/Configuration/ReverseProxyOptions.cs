namespace API.Configuration;

/// <summary>
/// Which reverse proxies may set X-Forwarded-For / X-Forwarded-Proto, bound from "ReverseProxy"
/// (env: ReverseProxy__TrustedNetworks). Loopback is always trusted. Trusting a network lets anything
/// in it spoof client IPs, which feed the rate limiter, so list only the proxy's own network
/// (e.g. the Docker network's CIDR).
/// </summary>
public sealed class ReverseProxyOptions
{
    public const string SectionName = "ReverseProxy";

    /// <summary>Comma-separated CIDR ranges, e.g. "172.18.0.0/16".</summary>
    public string TrustedNetworks { get; set; } = string.Empty;

    public IEnumerable<System.Net.IPNetwork> GetTrustedNetworks() =>
        TrustedNetworks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(System.Net.IPNetwork.Parse);
}
