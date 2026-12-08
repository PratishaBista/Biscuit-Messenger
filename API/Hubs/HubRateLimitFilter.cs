using System.Threading.RateLimiting;
using Microsoft.AspNetCore.SignalR;

namespace API.Hubs;

/// <summary>
/// Per-user token bucket over all hub method invocations, shared across that user's connections, so
/// opening more tabs gives no extra quota. Stops message flooding and typing-event spam. In-process,
/// like presence (ADR-0001).
/// </summary>
public sealed class HubRateLimitFilter(ILogger<HubRateLimitFilter> logger) : IHubFilter, IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(
        key => RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = 30,                              // burst
            TokensPerPeriod = 10,                         // sustained 10 calls/s
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        }));

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var key = invocationContext.Context.UserIdentifier ?? invocationContext.Context.ConnectionId;

        using var lease = _limiter.AttemptAcquire(key);
        if (!lease.IsAcquired)
        {
            logger.LogWarning("Hub rate limit hit by {UserId} on {Method}", key, invocationContext.HubMethodName);
            throw new HubException("Too many requests. Slow down.");
        }

        return await next(invocationContext);
    }

    public void Dispose() => _limiter.Dispose();
}
