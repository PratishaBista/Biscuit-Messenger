namespace API.Services.Presence;

/// <summary>
/// Thread-safe in-memory presence registry: userId → set of connection ids.
/// A single lock makes each "check, then mutate" transition atomic. A per-key ConcurrentDictionary alone
/// would still race between "remove last connection" and "add a new connection" for the same user.
/// </summary>
public sealed class PresenceTracker : IPresenceTracker
{
    private readonly Dictionary<string, HashSet<string>> _connections = new();
    private readonly Lock _lock = new();

    public bool UserConnected(string userId, string connectionId)
    {
        lock (_lock)
        {
            if (!_connections.TryGetValue(userId, out var set))
            {
                set = new HashSet<string>();
                _connections[userId] = set;
            }

            set.Add(connectionId);
            return set.Count == 1;
        }
    }

    public bool UserDisconnected(string userId, string connectionId)
    {
        lock (_lock)
        {
            if (!_connections.TryGetValue(userId, out var set) || !set.Remove(connectionId))
            {
                return false;
            }

            if (set.Count > 0)
            {
                return false;
            }

            _connections.Remove(userId);
            return true;
        }
    }

    public bool IsOnline(string userId)
    {
        lock (_lock)
        {
            return _connections.ContainsKey(userId);
        }
    }

    public IReadOnlySet<string> GetOnlineUserIds()
    {
        lock (_lock)
        {
            return _connections.Keys.ToHashSet();
        }
    }

    public IReadOnlyList<string> GetConnectionIds(string userId)
    {
        lock (_lock)
        {
            return _connections.TryGetValue(userId, out var set) ? set.ToList() : [];
        }
    }
}
