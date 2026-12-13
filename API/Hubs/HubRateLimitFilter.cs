using System.Threading.RateLimiting;
using Microsoft.AspNetCore.SignalR;

namespace API.Hubs;

/// <summary>
/// Per-user token buckets over hub method invocations, shared across that user's connections, so opening more
/// tabs gives no extra quota. Stops message flooding and typing-event spam. In-process, like presence (ADR-0001).
///
/// ICE candidates get their own, larger bucket: a browser trickles a burst of them while a call connects, and
/// that burst must neither be throttled nor eat the quota for chatting.
/// </summary>
public sealed class HubRateLimitFilter(ILogger<HubRateLimitFilter> logger) : IHubFilter, IDisposable
{
    private readonly PartitionedRateLimiter<string> _general = PartitionedRateLimiter.Create<string, string>(
        key => RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = 30,                              // burst
            TokensPerPeriod = 10,                         // sustained 10 calls/s
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        }));

    private readonly PartitionedRateLimiter<string> _iceCandidates = PartitionedRateLimiter.Create<string, string>(
        key => RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = 100,
            TokensPerPeriod = 25,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        }));

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var key = invocationContext.Context.UserIdentifier ?? invocationContext.Context.ConnectionId;
        var limiter = invocationContext.HubMethodName == nameof(ChatHub.SendIceCandidate) ? _iceCandidates : _general;

        using var lease = limiter.AttemptAcquire(key);
        if (!lease.IsAcquired)
        {
            logger.LogWarning("Hub rate limit hit by {UserId} on {Method}", key, invocationContext.HubMethodName);
            throw new HubException("Too many requests. Slow down.");
        }

        return await next(invocationContext);
    }

    public void Dispose()
    {
        _general.Dispose();
        _iceCandidates.Dispose();
    }
}
