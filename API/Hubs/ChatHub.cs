using API.Common;
using API.Data;
using API.DTOs;
using API.Extensions;
using API.Models;
using API.Services.Blocks;
using API.Services.Calls;
using API.Services.Presence;
using API.Services.Sessions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace API.Hubs;

/// <summary>
/// Real-time messaging and presence.
///
/// Users are addressed by user id (<c>Clients.User(id)</c> reaches every connection of that user), so
/// several tabs or devices per user work. Anything personal (user list, unread counts, history) is
/// returned only to the calling connection, never broadcast.
///
/// Server → client events:
///   UserOnline(userId)            a user opened their first connection
///   UserOffline(userId)           a user closed their last connection
///   ReceiveNewMessage(message)    new message, sent to the recipient and to all of the sender's connections
///   MessagesRead(readerId, otherUserId)  readerId has read everything otherUserId sent them
///   UserTyping(userId)            that user is typing to you
///   UsersChanged()                your own online status setting changed: call GetUsers again
///
/// Calls (WebRTC signaling) are in ChatHub.Calls.cs, blocking in ChatHub.Blocks.cs.
/// </summary>
[Authorize]
public partial class ChatHub(
    AppDbContext db,
    IPresenceTracker presence,
    PresenceAnnouncer announcer,
    ICallTracker calls,
    IceServerProvider iceServers,
    SessionService sessions,
    BlockService blocks,
    SessionConnections sessionConnections,
    TimeProvider clock,
    ILogger<ChatHub> logger) : Hub
{
    public const int PageSize = 30;

    private string CurrentUserId => Context.User!.GetUserId();
    private Guid CurrentSessionId => Context.User!.FindSessionId()!.Value; // the cookie handler rejects principals without one

    public override async Task OnConnectedAsync()
    {
        var userId = CurrentUserId;

        // Register presence BEFORE any await. The client's start() resolves at the handshake, which comes
        // before this method finishes. If an await came first, a user closing another tab in that window
        // would count as their last connection and flap offline/online, and GetUsers from other users
        // would miss them.
        var cameOnline = presence.UserConnected(userId, Context.ConnectionId);
        sessionConnections.Add(CurrentSessionId, Context);

        // Checked again now that the connection is registered: a logout during the handshake would miss it.
        if (!await sessions.IsActiveAsync(CurrentSessionId))
        {
            presence.UserDisconnected(userId, Context.ConnectionId);
            sessionConnections.Remove(CurrentSessionId, Context.ConnectionId);
            logger.LogWarning("Rejecting hub connection for an ended session of user {UserId}", userId);
            Context.Abort();
            return;
        }

        if (cameOnline && await announcer.ShowsStatusAsync(userId))
        {
            await announcer.AnnounceAsync(userId, isOnline: true);
        }

        logger.LogInformation("User {UserId} connected ({ConnectionId})", userId, Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = CurrentUserId;

        var wentOffline = presence.UserDisconnected(userId, Context.ConnectionId);
        sessionConnections.Remove(CurrentSessionId, Context.ConnectionId);

        // A call can't outlive the tab that carries its signaling.
        await EndCallsForClosedConnection(userId, wentOffline);

        if (wentOffline && await announcer.ShowsStatusAsync(userId))
        {
            await announcer.AnnounceAsync(userId, isOnline: false);
        }

        if (exception is null)
            logger.LogInformation("User {UserId} disconnected ({ConnectionId})", userId, Context.ConnectionId);
        else
            logger.LogWarning(exception, "User {UserId} connection {ConnectionId} dropped", userId, Context.ConnectionId);

        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>How this connection is carried, e.g. "WebSockets". Clients also time this call to measure latency.</summary>
    public string GetTransport() =>
        Context.Features.Get<IHttpTransportFeature>()?.TransportType.ToString() ?? "Unknown";

    /// <summary>All other users with online state and the caller's unread count from each. Call on (re)connect.</summary>
    public async Task<IReadOnlyList<OnlineUserDto>> GetUsers()
    {
        var me = CurrentUserId;
        var seesStatus = await announcer.ShowsStatusAsync(me);

        var users = await db.Users
            .AsNoTracking()
            .Where(u => u.Id != me && u.EmailConfirmed)
            .Select(u => new
            {
                u.Id,
                u.UserName,
                u.ProfileImage,
                u.ShowOnlineStatus,
                IsBlocked = db.Blocks.Any(b => b.BlockerId == me && b.BlockedId == u.Id),
                BlockedMe = db.Blocks.Any(b => b.BlockerId == u.Id && b.BlockedId == me),
                Unread = db.Messages.Count(m => m.ReceiverId == me && m.SenderId == u.Id && !m.IsRead),
            })
            .ToListAsync();

        var online = presence.GetOnlineUserIds();

        return users
            .Select(u => new OnlineUserDto(u.Id, u.UserName!, u.ProfileImage,
                IsOnline: seesStatus ? u.ShowOnlineStatus && online.Contains(u.Id) && !u.IsBlocked && !u.BlockedMe : null,
                UnreadCount: u.IsBlocked ? 0 : u.Unread, u.IsBlocked))
            .OrderByDescending(u => u.IsOnline)
            .ThenBy(u => u.UserName)
            .ToList();
    }

    /// <summary>
    /// One page (oldest → newest) of the conversation between the caller and <paramref name="otherUserId"/>.
    /// Pass <paramref name="before"/> = null for the newest page, then the returned <c>NextCursor</c> for older
    /// pages (keyset pagination, ADR-0005). Only the caller's own conversations can be read: every query is
    /// filtered by the caller's id. Reading does not mark anything read; see <see cref="MarkConversationRead"/>.
    /// </summary>
    public async Task<MessagePageDto> LoadMessages(string otherUserId, string? before)
    {
        var me = CurrentUserId;
        if (string.IsNullOrEmpty(otherUserId) || otherUserId == me)
            throw new HubException("Invalid conversation.");

        var query = db.Messages
            .AsNoTracking()
            .Where(m => (m.SenderId == me && m.ReceiverId == otherUserId) || (m.SenderId == otherUserId && m.ReceiverId == me));

        if (before is not null)
        {
            if (!MessageCursor.TryDecode(before, out var cursor))
                throw new HubException("Invalid cursor.");

            query = query.Where(m => m.CreatedDate < cursor.CreatedDate || (m.CreatedDate == cursor.CreatedDate && m.Id < cursor.Id));
        }

        // One extra row tells us whether an older page exists without a COUNT query.
        var rows = await query
            .OrderByDescending(m => m.CreatedDate).ThenByDescending(m => m.Id)
            .Take(PageSize + 1)
            .Select(m => new MessageResponseDto(m.Id, m.ClientMessageId, m.SenderId, m.ReceiverId, m.Content, m.CreatedDate,
                m.SenderId == me ? m.ReadReceiptSent : m.IsRead))
            .ToListAsync();

        var hasMore = rows.Count > PageSize;
        if (hasMore) rows.RemoveAt(PageSize);

        var nextCursor = hasMore ? new MessageCursor(rows[^1].CreatedDate, rows[^1].Id).Encode() : null;
        rows.Reverse();

        return new MessagePageDto(rows, nextCursor);
    }

    /// <summary>
    /// Marks everything <paramref name="otherUserId"/> sent the caller as read. Clients call this while the
    /// conversation is open and visible. Sends <c>MessagesRead</c> to both users: a read receipt for the
    /// sender, and an unread-badge reset for the caller's other tabs.
    /// </summary>
    public async Task MarkConversationRead(string otherUserId)
    {
        var me = CurrentUserId;
        if (string.IsNullOrEmpty(otherUserId) || otherUserId == me) return;

        // Receipts are mutual, like online status, and never cross a block.
        var sendReceipt = await blocks.GetStateAsync(me, otherUserId) == BlockState.None
            && await db.Users.CountAsync(u => (u.Id == me || u.Id == otherUserId) && u.SendReadReceipts) == 2;

        var marked = await db.Messages
            .Where(m => m.SenderId == otherUserId && m.ReceiverId == me && !m.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsRead, true).SetProperty(m => m.ReadReceiptSent, sendReceipt));

        if (marked > 0)
        {
            if (sendReceipt)
            {
                // A receipt covers the conversation up to here, including anything read earlier without one.
                await db.Messages
                    .Where(m => m.SenderId == otherUserId && m.ReceiverId == me && m.IsRead && !m.ReadReceiptSent)
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.ReadReceiptSent, true));
            }

            string[] recipients = sendReceipt ? [otherUserId, me] : [me]; // my other tabs always need to know
            await Clients.Users(recipients).SendAsync("MessagesRead", me, otherUserId);
        }
    }

    /// <summary>
    /// Persists a message, then delivers it. Returns the stored message so the sending tab can reconcile its
    /// optimistic copy. Idempotent per <see cref="MessageRequestDto.ClientMessageId"/>: a retry of a send that
    /// already succeeded returns the stored message and does not deliver it again.
    /// </summary>
    public async Task<MessageResponseDto> SendMessage(MessageRequestDto request)
    {
        var me = CurrentUserId;
        var content = request.Content?.Trim() ?? string.Empty;

        if (request.ClientMessageId == Guid.Empty)
            throw new HubException("Message id is required.");
        if (content.Length == 0)
            throw new HubException("Message cannot be empty.");
        if (content.Length > Message.MaxContentLength)
            throw new HubException($"Message cannot exceed {Message.MaxContentLength} characters.");
        if (string.IsNullOrEmpty(request.ReceiverId) || request.ReceiverId == me)
            throw new HubException("Invalid recipient.");

        var existing = await FindSentMessage(me, request.ClientMessageId);
        if (existing is not null)
            return AcknowledgeDuplicate(existing, request);

        if (!await db.Users.AnyAsync(u => u.Id == request.ReceiverId && u.EmailConfirmed))
            throw new HubException("Recipient not found.");

        switch (await blocks.GetStateAsync(me, request.ReceiverId))
        {
            case BlockState.ByMe:
                throw new HubException("You blocked this person. Unblock them to send messages.");
            case BlockState.ByThem:
                throw new HubException("This person can't receive your messages.");
        }

        var createdDate = TruncateToMicroseconds(clock.GetUtcNow().UtcDateTime);

        // Persist before notifying anyone. ON CONFLICT makes a concurrent retry of the same send (e.g. on a new
        // connection after a reconnect, while the first is still saving) a normal outcome, not a logged exception.
        var inserted = await db.Database.SqlQuery<int>($"""
            INSERT INTO "Messages" ("ClientMessageId", "SenderId", "ReceiverId", "Content", "CreatedDate", "IsRead", "ReadReceiptSent")
            VALUES ({request.ClientMessageId}, {me}, {request.ReceiverId}, {content}, {createdDate}, FALSE, FALSE)
            ON CONFLICT ("SenderId", "ClientMessageId") DO NOTHING
            RETURNING "Id" AS "Value"
            """).ToListAsync();

        if (inserted.Count == 0)
        {
            existing = await FindSentMessage(me, request.ClientMessageId);
            return AcknowledgeDuplicate(existing!, request);
        }

        var dto = new MessageResponseDto(inserted[0], request.ClientMessageId, me, request.ReceiverId, content, createdDate, IsRead: false);
        await Clients.Users(request.ReceiverId, me).SendAsync("ReceiveNewMessage", dto);

        logger.LogDebug("Message {MessageId} from {SenderId} to {ReceiverId} delivered", dto.Id, me, request.ReceiverId);
        return dto;
    }

    public async Task NotifyTyping(string recipientUserId)
    {
        var me = CurrentUserId;
        if (string.IsNullOrEmpty(recipientUserId) || recipientUserId == me) return;
        if (await blocks.GetStateAsync(me, recipientUserId) != BlockState.None) return;
        if (!await announcer.ShowsStatusAsync(me)) return; // typing would give away that they're online

        await Clients.User(recipientUserId).SendAsync("UserTyping", me);
    }

    private Task<MessageResponseDto?> FindSentMessage(string senderId, Guid clientMessageId) =>
        db.Messages
            .AsNoTracking()
            .Where(m => m.SenderId == senderId && m.ClientMessageId == clientMessageId)
            .Select(m => new MessageResponseDto(m.Id, m.ClientMessageId, m.SenderId, m.ReceiverId, m.Content, m.CreatedDate, m.ReadReceiptSent))
            .FirstOrDefaultAsync();

    private MessageResponseDto AcknowledgeDuplicate(MessageResponseDto stored, MessageRequestDto request)
    {
        // The same id reused for a different conversation is a client bug, not a retry.
        if (stored.ReceiverId != request.ReceiverId)
            throw new HubException("Message id already used.");

        logger.LogDebug("Duplicate send of message {MessageId} by {SenderId} acknowledged", stored.Id, stored.SenderId);
        return stored;
    }

    // timestamptz stores microseconds. Truncating up front means the timestamp returned to clients now is
    // identical to the one read back later, so ordering and cursors agree.
    private static DateTime TruncateToMicroseconds(DateTime value) =>
        new(value.Ticks - value.Ticks % 10, DateTimeKind.Utc);
}
