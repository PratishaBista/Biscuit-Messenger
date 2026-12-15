using System.Threading.RateLimiting;

namespace API.Services.Email;

/// <summary>Caps emails per address, because anyone can type someone else's address into these forms.</summary>
public sealed class EmailAddressLimiter : IDisposable
{
    public const int PerWindow = 5;

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetFixedWindowLimiter(address.ToUpperInvariant(), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = PerWindow,
            Window = TimeSpan.FromMinutes(15),
            QueueLimit = 0,
        }));

    public bool TryAcquire(string address)
    {
        using var lease = _limiter.AttemptAcquire(address);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
