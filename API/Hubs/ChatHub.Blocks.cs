using API.Services.Calls;
using Microsoft.AspNetCore.SignalR;

namespace API.Hubs;

/// <summary>
/// Blocking. One person blocks, and contact is cut in both directions: messages, calls, typing and presence.
/// The blocked person isn't told; the blocker simply looks offline to them from then on.
///
/// Server → client events:
///   BlockChanged(userId, isBlocked)   to all of the blocker's own connections
/// </summary>
public partial class ChatHub
{
    public async Task BlockUser(string userId)
    {
        var me = CurrentUserId;
        if (string.IsNullOrEmpty(userId) || userId == me)
            throw new HubException("Invalid user.");
        if (!await blocks.BlockAsync(me, userId))
            throw new HubException("User not found.");

        // After saving the block: a call being placed right now checks again once it is registered, so it is
        // either ended here or refuses itself.
        if (calls.RemoveBetween(me, userId) is { } call) await NotifyEndedByBlock(call, me);

        await Clients.User(me).SendAsync("BlockChanged", userId, true);
        await Clients.User(me).SendAsync("UserOffline", userId);
        await Clients.User(userId).SendAsync("UserOffline", me);

        logger.LogInformation("User {UserId} blocked {BlockedId}", me, userId);
    }

    public async Task UnblockUser(string userId)
    {
        var me = CurrentUserId;
        if (string.IsNullOrEmpty(userId) || !await blocks.UnblockAsync(me, userId)) return;

        await Clients.User(me).SendAsync("BlockChanged", userId, false);

        await announcer.ReintroduceAsync(me, userId); // unless they blocked me as well

        logger.LogInformation("User {UserId} unblocked {BlockedId}", me, userId);
    }

    private async Task NotifyEndedByBlock(CallSession call, string blockerId)
    {
        if (call.IsAccepted)
        {
            await Clients.Clients([call.CallerConnectionId, call.CalleeConnectionId!]).SendAsync("CallEnded", call.Id, "ended");
            return;
        }

        // Still ringing: to the other person it looks like an ordinary cancel or decline.
        var byCaller = blockerId == call.CallerId;
        await Clients.Client(call.CallerConnectionId).SendAsync("CallEnded", call.Id, byCaller ? "ended" : "rejected");
        await Clients.User(call.CalleeId).SendAsync("CallEnded", call.Id, byCaller ? "cancelled" : "answered-elsewhere");
    }
}
