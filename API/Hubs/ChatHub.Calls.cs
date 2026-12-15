using API.DTOs;
using API.Extensions;
using API.Services.Blocks;
using API.Services.Calls;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace API.Hubs;

/// <summary>
/// 1-to-1 call setup and WebRTC signaling. Media flows peer to peer; the server only relays the session
/// descriptions and ICE candidates, and only between the two connections that are in the call.
///
/// Flow: CallUser → IncomingCall (every callee tab rings) → AcceptCall → CallAccepted (to the caller's tab) →
/// SendOffer / SendAnswer / SendIceCandidate, relayed as ReceiveOffer / ReceiveAnswer / ReceiveIceCandidate →
/// EndCall → CallEnded.
///
/// Server → client events:
///   IncomingCall({ callId, caller, kind })   to every connection of the callee
///   CallAccepted(callId)                     to the caller's connection
///   CallEnded(callId, reason)                reason: rejected | cancelled | ended | disconnected | answered-elsewhere
///   ReceiveOffer / ReceiveAnswer(callId, sdp), ReceiveIceCandidate(callId, candidate)   to the peer's connection
/// </summary>
public partial class ChatHub
{
    // Generous upper bounds: a real offer is a few KB and a candidate a few hundred bytes.
    private const int MaxSdpLength = 20_000;
    private const int MaxCandidateLength = 2_000;

    private const string RelayUnavailable = "Hide my IP is on, but the call relay isn't available right now.";

    /// <summary>
    /// The configuration for each new RTCPeerConnection: ICE servers with short-lived TURN credentials, and whether
    /// the caller of this method wants relayed calls only. Refuses rather than falling back to a direct connection.
    /// </summary>
    public async Task<RtcConfigDto> GetRtcConfig()
    {
        var me = CurrentUserId;
        var hideIp = await db.Users.Where(u => u.Id == me).Select(u => u.HideIpInCalls).FirstOrDefaultAsync();
        if (hideIp && !iceServers.RelayAvailable)
            throw new HubException(RelayUnavailable);

        return new RtcConfigDto(iceServers.GetFor(me, relayOnly: hideIp), hideIp ? "relay" : "all");
    }

    /// <summary>Rings every tab of <paramref name="targetUserId"/>. Returns the call id, which every later call method takes.</summary>
    public async Task<Guid> CallUser(string targetUserId, string kind)
    {
        var me = CurrentUserId;

        if (!CallKinds.IsValid(kind))
            throw new HubException("Invalid call type.");
        if (string.IsNullOrEmpty(targetUserId) || targetUserId == me)
            throw new HubException("Invalid call target.");
        if (!presence.IsOnline(targetUserId))
            throw new HubException("User is offline.");
        await EnsureNotBlocked(me, targetUserId);

        var caller = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == me)
            .Select(u => new { u.Id, u.UserName, u.ProfileImage, u.HideIpInCalls })
            .FirstAsync();

        if (caller.HideIpInCalls && !iceServers.RelayAvailable)
            throw new HubException(RelayUnavailable); // before ringing anyone

        var call = new CallSession(Guid.NewGuid(), me, Context.ConnectionId, targetUserId, kind, clock.GetUtcNow());
        switch (calls.TryStart(call))
        {
            case CallStartResult.CallerBusy:
                throw new HubException("You are already in a call.");
            case CallStartResult.CalleeBusy:
                throw new HubException("User is busy.");
        }

        try
        {
            // Again, now that the call is registered: a block saved in between would have missed it.
            await EnsureNotBlocked(me, targetUserId);
        }
        catch
        {
            calls.Remove(call.Id, me);
            throw;
        }

        var callerDto = new CallPeerDto(caller.Id, caller.UserName!, caller.ProfileImage);
        await Clients.User(targetUserId).SendAsync("IncomingCall", new IncomingCallDto(call.Id, callerDto, kind));

        logger.LogInformation("Call {CallId} ({Kind}) from {CallerId} to {CalleeId} ringing", call.Id, kind, me, targetUserId);
        return call.Id;
    }

    /// <summary>Someone who was blocked gets the same answer as for a user who is really offline.</summary>
    private async Task EnsureNotBlocked(string me, string targetUserId)
    {
        switch (await blocks.GetStateAsync(me, targetUserId))
        {
            case BlockState.ByMe:
                throw new HubException("You blocked this person. Unblock them to call.");
            case BlockState.ByThem:
                throw new HubException("User is offline.");
        }
    }

    /// <summary>Answers on this connection. The caller's tab is told to start the WebRTC offer; the callee's other tabs stop ringing.</summary>
    public async Task AcceptCall(Guid callId)
    {
        var me = CurrentUserId;
        var call = calls.TryAccept(callId, me, Context.ConnectionId)
            ?? throw new HubException("This call is no longer available.");

        await Clients.Client(call.CallerConnectionId).SendAsync("CallAccepted", call.Id);
        await NotifyOtherTabs(me, call.Id, "answered-elsewhere");

        logger.LogInformation("Call {CallId} accepted by {CalleeId}", call.Id, me);
    }

    /// <summary>
    /// Declines a ringing call. Unlike <see cref="EndCall"/> it never touches an answered one: the user may have
    /// answered in another tab a moment earlier.
    /// </summary>
    public async Task RejectCall(Guid callId)
    {
        var call = calls.TryReject(callId, CurrentUserId);
        if (call is not null) await NotifyRejected(call);
    }

    /// <summary>
    /// Hangs up or cancels, depending on the state. Idempotent: ending a call that is already gone does
    /// nothing, because both sides often hang up at the same moment.
    /// </summary>
    public async Task EndCall(Guid callId)
    {
        var me = CurrentUserId;
        var call = calls.Remove(callId, me);
        if (call is null) return;

        if (call.IsAccepted)
        {
            await NotifyParticipantsExceptMe(call, "ended");
        }
        else if (me == call.CallerId)
        {
            await Clients.User(call.CalleeId).SendAsync("CallEnded", call.Id, "cancelled");
        }
        else
        {
            await NotifyRejected(call);
        }

        logger.LogInformation("Call {CallId} ended by {UserId} ({State})", call.Id, me, call.IsAccepted ? "in call" : "ringing");
    }

    /// <summary>Caller → callee: the WebRTC offer.</summary>
    public Task SendOffer(Guid callId, string sdp) =>
        Relay(callId, "ReceiveOffer", sdp, MaxSdpLength, call => Context.ConnectionId == call.CallerConnectionId);

    /// <summary>Callee → caller: the WebRTC answer.</summary>
    public Task SendAnswer(Guid callId, string sdp) =>
        Relay(callId, "ReceiveAnswer", sdp, MaxSdpLength, call => Context.ConnectionId == call.CalleeConnectionId);

    /// <summary>Either direction: a trickled ICE candidate (the browser's RTCIceCandidateInit, as JSON).</summary>
    public Task SendIceCandidate(Guid callId, string candidate) =>
        Relay(callId, "ReceiveIceCandidate", candidate, MaxCandidateLength, _ => true, ignoreIfGone: true);

    /// <summary>
    /// Forwards a signaling payload to the other connection in the call. The payload is opaque to the server
    /// apart from its size, but only a participating connection can send it, and only to its peer.
    /// </summary>
    private async Task Relay(Guid callId, string clientMethod, string payload, int maxLength,
        Func<CallSession, bool> senderAllowed, bool ignoreIfGone = false)
    {
        if (string.IsNullOrEmpty(payload) || payload.Length > maxLength)
            throw new HubException("Invalid signaling payload.");

        var call = calls.Get(callId);
        var peer = call?.PeerConnectionOf(Context.ConnectionId);

        if (call is null || peer is null)
        {
            // Candidates keep trickling for a moment after a hang-up; that's normal, not an error.
            if (ignoreIfGone && (call is null || call.Involves(CurrentUserId))) return;
            throw new HubException("You are not in this call.");
        }

        if (!senderAllowed(call))
            throw new HubException("You are not in this call.");

        await Clients.Client(peer).SendAsync(clientMethod, call.Id, payload);
    }

    private async Task EndCallsForClosedConnection(string userId, bool wentOffline)
    {
        foreach (var call in calls.RemoveForConnection(userId, Context.ConnectionId, wentOffline))
        {
            if (call.IsAccepted)
            {
                await NotifyParticipantsExceptMe(call, "disconnected");
            }
            else if (userId == call.CallerId)
            {
                await Clients.User(call.CalleeId).SendAsync("CallEnded", call.Id, "cancelled");
            }
            else
            {
                await Clients.Client(call.CallerConnectionId).SendAsync("CallEnded", call.Id, "disconnected");
            }

            logger.LogInformation("Call {CallId} ended: {UserId}'s connection closed", call.Id, userId);
        }
    }

    private async Task NotifyRejected(CallSession call)
    {
        await Clients.Client(call.CallerConnectionId).SendAsync("CallEnded", call.Id, "rejected");
        await NotifyOtherTabs(call.CalleeId, call.Id, "answered-elsewhere");
        logger.LogInformation("Call {CallId} declined by {CalleeId}", call.Id, call.CalleeId);
    }

    private Task NotifyParticipantsExceptMe(CallSession call, string reason)
    {
        var targets = new[] { call.CallerConnectionId, call.CalleeConnectionId! }
            .Where(id => id != Context.ConnectionId)
            .ToList();
        return Clients.Clients(targets).SendAsync("CallEnded", call.Id, reason);
    }

    /// <summary>Stops the ringing in the user's other tabs.</summary>
    private Task NotifyOtherTabs(string userId, Guid callId, string reason)
    {
        var others = presence.GetConnectionIds(userId).Where(id => id != Context.ConnectionId).ToList();
        return others.Count == 0 ? Task.CompletedTask : Clients.Clients(others).SendAsync("CallEnded", callId, reason);
    }
}
