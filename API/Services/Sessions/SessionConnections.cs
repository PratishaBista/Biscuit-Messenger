using Microsoft.AspNetCore.SignalR;

namespace API.Services.Sessions;

/// <summary>
/// Open hub connections per login session. A WebSocket is only authenticated when it opens, so ending a session
/// also has to close the connections it opened. In process, like presence (ADR-0001).
/// </summary>
public sealed class SessionConnections
{
    private readonly Dictionary<Guid, Dictionary<string, HubCallerContext>> _connections = new();
    private readonly Lock _lock = new();

    public void Add(Guid sessionId, HubCallerContext connection)
    {
        lock (_lock)
        {
            if (!_connections.TryGetValue(sessionId, out var open))
            {
                _connections[sessionId] = open = new Dictionary<string, HubCallerContext>();
            }
            open[connection.ConnectionId] = connection;
        }
    }

    public void Remove(Guid sessionId, string connectionId)
    {
        lock (_lock)
        {
            if (_connections.TryGetValue(sessionId, out var open) && open.Remove(connectionId) && open.Count == 0)
            {
                _connections.Remove(sessionId);
            }
        }
    }

    public void CloseAll(Guid sessionId)
    {
        List<HubCallerContext> open;
        lock (_lock)
        {
            open = _connections.TryGetValue(sessionId, out var found) ? found.Values.ToList() : [];
        }
        // Outside the lock: aborting runs OnDisconnectedAsync, which calls Remove.
        foreach (var connection in open) connection.Abort();
    }
}
