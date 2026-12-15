namespace API.Services.Calls;

public enum CallStartResult
{
    Started,
    CallerBusy,
    CalleeBusy,
}

/// <summary>
/// Calls that are ringing or in progress. A user takes part in at most one at a time, which is how "busy" is
/// decided. In process, like presence (ADR-0001).
/// </summary>
public interface ICallTracker
{
    /// <summary>Ends the call between these two users, if there is one, and returns it.</summary>
    CallSession? RemoveBetween(string userId, string otherUserId);

    /// <summary>Unanswered calls older than this are dropped. Clients give up sooner.</summary>
    static readonly TimeSpan RingTimeout = TimeSpan.FromSeconds(60);

    CallStartResult TryStart(CallSession call);

    CallSession? Get(Guid callId);

    /// <summary>Accepts a ringing call addressed to <paramref name="calleeId"/>. Null if it is gone, expired or already answered.</summary>
    CallSession? TryAccept(Guid callId, string calleeId, string connectionId);

    /// <summary>
    /// Declines a call that is still ringing for <paramref name="calleeId"/>. Null if it is gone or was already
    /// answered, so a late decline in one tab can't hang up a call the user just answered in another.
    /// </summary>
    CallSession? TryReject(Guid callId, string calleeId);

    /// <summary>Removes the call if <paramref name="userId"/> takes part in it. Null if there was nothing to remove.</summary>
    CallSession? Remove(Guid callId, string userId);

    /// <summary>
    /// Removes the calls a closed connection was part of, plus calls ringing for the user when that was their
    /// last connection (<paramref name="userWentOffline"/>).
    /// </summary>
    IReadOnlyList<CallSession> RemoveForConnection(string userId, string connectionId, bool userWentOffline);
}
