namespace API.Services.Calls;

public static class CallKinds
{
    public const string Audio = "audio";
    public const string Video = "video";

    public static bool IsValid(string? kind) => kind is Audio or Video;
}

/// <summary>
/// A 1-to-1 call. It is bound to the caller's connection (the tab that placed it) and, once accepted, to the
/// callee's accepting connection, so signaling never leaks into the users' other tabs. Immutable: the tracker
/// swaps whole instances under its lock.
/// </summary>
public sealed record CallSession(
    Guid Id,
    string CallerId,
    string CallerConnectionId,
    string CalleeId,
    string Kind,
    DateTimeOffset CreatedAt,
    string? CalleeConnectionId = null)
{
    public bool IsAccepted => CalleeConnectionId is not null;

    public bool Involves(string userId) => userId == CallerId || userId == CalleeId;

    /// <summary>The other participant's connection, if <paramref name="connectionId"/> is one of the two in an accepted call.</summary>
    public string? PeerConnectionOf(string connectionId) =>
        !IsAccepted ? null
        : connectionId == CallerConnectionId ? CalleeConnectionId
        : connectionId == CalleeConnectionId ? CallerConnectionId
        : null;
}
