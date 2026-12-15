using API.Data;
using API.Hubs;
using API.Services.Blocks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace API.Services.Presence;

/// <summary>
/// Who may see whether whom is online. Seeing is mutual: someone who hides their own status doesn't see anybody
/// else's, and people who blocked each other never see each other's.
/// </summary>
public sealed class PresenceAnnouncer(
    AppDbContext db, BlockService blocks, IPresenceTracker presence, IHubContext<ChatHub> hub)
{
    public Task<bool> ShowsStatusAsync(string userId) =>
        db.Users.Where(u => u.Id == userId).Select(u => u.ShowOnlineStatus).FirstOrDefaultAsync();

    /// <summary>
    /// Sends UserOnline or UserOffline to everyone who may see this user's status. Doesn't look at the user's own
    /// setting: the caller does, because turning it off has to announce "offline" one last time.
    /// </summary>
    public async Task AnnounceAsync(string userId, bool isOnline)
    {
        var excluded = (await blocks.GetCutOffUserIdsAsync(userId)).ToHashSet();
        excluded.UnionWith(await HidingAmongAsync(presence.GetOnlineUserIds()));
        excluded.Add(userId);

        var connections = excluded.SelectMany(presence.GetConnectionIds).ToList();
        await hub.Clients.AllExcept(connections).SendAsync(isOnline ? "UserOnline" : "UserOffline", userId);
    }

    /// <summary>Tells two users about each other again, as far as both show their status and neither blocked the other.</summary>
    public async Task ReintroduceAsync(string userId, string otherUserId)
    {
        if (await blocks.GetStateAsync(userId, otherUserId) != BlockState.None) return;
        if ((await HidingAmongAsync([userId, otherUserId])).Count > 0) return;

        if (presence.IsOnline(otherUserId)) await hub.Clients.User(userId).SendAsync("UserOnline", otherUserId);
        if (presence.IsOnline(userId)) await hub.Clients.User(otherUserId).SendAsync("UserOnline", userId);
    }

    /// <summary>Call after saving a change of the user's own setting.</summary>
    public async Task OnSettingChangedAsync(string userId, bool showsStatus)
    {
        if (!showsStatus) await AnnounceAsync(userId, isOnline: false);
        else if (presence.IsOnline(userId)) await AnnounceAsync(userId, isOnline: true);

        await hub.Clients.User(userId).SendAsync("UsersChanged"); // what this user may see changed too
    }

    private Task<List<string>> HidingAmongAsync(IEnumerable<string> userIds)
    {
        var ids = userIds.ToList();
        return db.Users.Where(u => ids.Contains(u.Id) && !u.ShowOnlineStatus).Select(u => u.Id).ToListAsync();
    }
}
