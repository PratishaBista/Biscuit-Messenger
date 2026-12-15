namespace API.Services.Calls;

/// <summary>Thread-safe in-memory call registry. One lock keeps "check both users free, then add" atomic.</summary>
public sealed class CallTracker(TimeProvider clock) : ICallTracker
{
    private readonly Dictionary<Guid, CallSession> _calls = new();
    private readonly Lock _lock = new();

    public CallStartResult TryStart(CallSession call)
    {
        lock (_lock)
        {
            DropExpiredRinging();

            if (_calls.Values.Any(c => c.Involves(call.CallerId))) return CallStartResult.CallerBusy;
            if (_calls.Values.Any(c => c.Involves(call.CalleeId))) return CallStartResult.CalleeBusy;

            _calls[call.Id] = call;
            return CallStartResult.Started;
        }
    }

    public CallSession? RemoveBetween(string userId, string otherUserId)
    {
        lock (_lock)
        {
            var call = _calls.Values.FirstOrDefault(c => c.Involves(userId) && c.Involves(otherUserId));
            if (call is not null) _calls.Remove(call.Id);
            return call;
        }
    }

    public CallSession? Get(Guid callId)
    {
        lock (_lock)
        {
            return _calls.GetValueOrDefault(callId);
        }
    }

    public CallSession? TryAccept(Guid callId, string calleeId, string connectionId)
    {
        lock (_lock)
        {
            DropExpiredRinging();

            if (!_calls.TryGetValue(callId, out var call) || call.CalleeId != calleeId || call.IsAccepted)
            {
                return null;
            }

            var accepted = call with { CalleeConnectionId = connectionId };
            _calls[callId] = accepted;
            return accepted;
        }
    }

    public CallSession? TryReject(Guid callId, string calleeId)
    {
        lock (_lock)
        {
            if (!_calls.TryGetValue(callId, out var call) || call.CalleeId != calleeId || call.IsAccepted)
            {
                return null;
            }

            _calls.Remove(callId);
            return call;
        }
    }

    public CallSession? Remove(Guid callId, string userId)
    {
        lock (_lock)
        {
            if (!_calls.TryGetValue(callId, out var call) || !call.Involves(userId))
            {
                return null;
            }

            _calls.Remove(callId);
            return call;
        }
    }

    public IReadOnlyList<CallSession> RemoveForConnection(string userId, string connectionId, bool userWentOffline)
    {
        lock (_lock)
        {
            var ended = _calls.Values
                .Where(c => c.CallerConnectionId == connectionId
                         || c.CalleeConnectionId == connectionId
                         || (userWentOffline && !c.IsAccepted && c.CalleeId == userId))
                .ToList();

            foreach (var call in ended)
            {
                _calls.Remove(call.Id);
            }

            return ended;
        }
    }

    private void DropExpiredRinging()
    {
        var cutoff = clock.GetUtcNow() - ICallTracker.RingTimeout;
        foreach (var call in _calls.Values.Where(c => !c.IsAccepted && c.CreatedAt < cutoff).ToList())
        {
            _calls.Remove(call.Id);
        }
    }
}
