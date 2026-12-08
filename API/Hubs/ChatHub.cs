using API.Data;
using API.DTOs;
using API.Extensions;
using API.Models;
using API.Services.Presence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace API.Hubs;

/// <summary>
/// Real-time messaging and presence.
///
/// Users are addressed by user id (<c>Clients.User(id)</c> reaches every connection of that user), so
/// several tabs or devices per user work. Anything personal (contact list, unread counts, history) is
/// returned only to the calling connection, never broadcast.
///
/// Server → client events:
///   UserOnline(userId)            a contact opened their first connection
///   UserOffline(userId)           a contact closed their last connection
///   ReceiveNewMessage(message)    new message, sent to the recipient and to all of the sender's connections
///   MessagesRead(readerId, otherUserId)  readerId has read everything otherUserId sent them
///   UserTyping(userId)            that user is typing to you
/// </summary>
[Authorize]
public class ChatHub(AppDbContext db, IPresenceTracker presence, ILogger<ChatHub> logger) : Hub
{
    public const int PageSize = 20;

    private string CurrentUserId => Context.User!.GetUserId();

    public override async Task OnConnectedAsync()
    {
        var userId = CurrentUserId;

        // Register presence BEFORE any await. The client's start() resolves at the handshake, which comes
        // before this method finishes. If an await came first, a user closing another tab in that window
        // would count as their last connection and flap offline/online, and GetUsers from other users
        // would miss them.
        var cameOnline = presence.UserConnected(userId, Context.ConnectionId);

        // The token may outlive the account.
        if (!await db.Users.AnyAsync(u => u.Id == userId))
        {
            presence.UserDisconnected(userId, Context.ConnectionId);
            logger.LogWarning("Rejecting hub connection for unknown user {UserId}", userId);
            Context.Abort();
            return;
        }

        if (cameOnline)
        {
            await Clients.Others.SendAsync("UserOnline", userId);
        }

        logger.LogInformation("User {UserId} connected ({ConnectionId})", userId, Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = CurrentUserId;

        if (presence.UserDisconnected(userId, Context.ConnectionId))
        {
            await Clients.Others.SendAsync("UserOffline", userId);
        }

        if (exception is null)
            logger.LogInformation("User {UserId} disconnected ({ConnectionId})", userId, Context.ConnectionId);
        else
            logger.LogWarning(exception, "User {UserId} connection {ConnectionId} dropped", userId, Context.ConnectionId);

        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>All other users with online state and the caller's unread count from each. Call on (re)connect.</summary>
    public async Task<IReadOnlyList<OnlineUserDto>> GetUsers()
    {
        var me = CurrentUserId;
        var baseUrl = Context.GetHttpContext()?.Request.GetPublicBaseUrl() ?? string.Empty;

        var users = await db.Users
            .AsNoTracking()
            .Where(u => u.Id != me)
            .Select(u => new
            {
                u.Id,
                u.UserName,
                u.FullName,
                u.ProfileImage,
                Unread = db.Messages.Count(m => m.ReceiverId == me && m.SenderId == u.Id && !m.IsRead),
            })
            .ToListAsync();

        var online = presence.GetOnlineUserIds();

        return users
            .Select(u => new OnlineUserDto(u.Id, u.UserName!, u.FullName, UserDto.ToAbsoluteUrl(u.ProfileImage, baseUrl), online.Contains(u.Id), u.Unread))
            .OrderByDescending(u => u.IsOnline)
            .ThenBy(u => u.UserName)
            .ToList();
    }

    /// <summary>
    /// One page (oldest → newest) of the conversation between the caller and <paramref name="otherUserId"/>,
    /// and marks the caller's received messages in that conversation as read.
    /// Only the caller's own conversations can be read: every query is filtered by the caller's id.
    /// </summary>
    public async Task<IReadOnlyList<MessageResponseDto>> LoadMessages(string otherUserId, int pageNumber = 1)
    {
        var me = CurrentUserId;
        pageNumber = Math.Max(1, pageNumber);

        var page = await db.Messages
            .AsNoTracking()
            .Where(m => (m.SenderId == me && m.ReceiverId == otherUserId) || (m.SenderId == otherUserId && m.ReceiverId == me))
            .OrderByDescending(m => m.CreatedDate).ThenByDescending(m => m.Id)
            .Skip((pageNumber - 1) * PageSize)
            .Take(PageSize)
            .Select(m => new MessageResponseDto(m.Id, m.SenderId, m.ReceiverId, m.Content, m.CreatedDate, m.IsRead))
            .ToListAsync();

        page.Reverse();

        var marked = await db.Messages
            .Where(m => m.SenderId == otherUserId && m.ReceiverId == me && !m.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsRead, true));

        if (marked > 0)
        {
            // Read receipt for the sender; also clears the unread badge in the reader's other tabs.
            await Clients.Users(otherUserId, me).SendAsync("MessagesRead", me, otherUserId);
        }

        return page;
    }

    /// <summary>Persists a message, then delivers it. Returns the stored message so the sending tab can reconcile.</summary>
    public async Task<MessageResponseDto> SendMessage(MessageRequestDto request)
    {
        var me = CurrentUserId;
        var content = request.Content?.Trim() ?? string.Empty;

        if (content.Length == 0)
            throw new HubException("Message cannot be empty.");
        if (content.Length > Message.MaxContentLength)
            throw new HubException($"Message cannot exceed {Message.MaxContentLength} characters.");
        if (string.IsNullOrEmpty(request.ReceiverId) || request.ReceiverId == me)
            throw new HubException("Invalid recipient.");
        if (!await db.Users.AnyAsync(u => u.Id == request.ReceiverId))
            throw new HubException("Recipient not found.");

        var message = new Message
        {
            SenderId = me,
            ReceiverId = request.ReceiverId,
            Content = content,
            CreatedDate = DateTime.UtcNow,
            IsRead = false,
        };

        db.Messages.Add(message);
        await db.SaveChangesAsync(); // persist before notifying anyone

        var dto = MessageResponseDto.From(message);
        await Clients.Users(request.ReceiverId, me).SendAsync("ReceiveNewMessage", dto);

        logger.LogDebug("Message {MessageId} from {SenderId} to {ReceiverId} delivered", message.Id, me, request.ReceiverId);
        return dto;
    }

    public async Task NotifyTyping(string recipientUserId)
    {
        var me = CurrentUserId;
        if (string.IsNullOrEmpty(recipientUserId) || recipientUserId == me) return;

        await Clients.User(recipientUserId).SendAsync("UserTyping", me);
    }
}
