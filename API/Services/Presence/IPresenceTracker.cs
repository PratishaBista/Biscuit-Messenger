namespace API.Services.Presence;

/// <summary>
/// Tracks which SignalR connections each user has open. A user is online while they have at least one
/// connection (several tabs or devices). Kept in process for now; a multi-instance deployment needs a
/// shared store such as Redis (ADR-0001).
/// </summary>
public interface IPresenceTracker
{
    /// <summary>Registers a connection. Returns true if this is the user's first connection (they just came online).</summary>
    bool UserConnected(string userId, string connectionId);

    /// <summary>Removes a connection. Returns true if it was the user's last connection (they just went offline).</summary>
    bool UserDisconnected(string userId, string connectionId);

    bool IsOnline(string userId);

    IReadOnlySet<string> GetOnlineUserIds();

    /// <summary>The user's open connections (empty when offline).</summary>
    IReadOnlyList<string> GetConnectionIds(string userId);
}
