using System.Net;
using API.DTOs;
using API.Models;
using API.Tests.Infrastructure;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;

namespace API.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class MessagingTests(ApiFixture api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<OnlineUserDto> ContactAsync(HubClient client, TestUser other) =>
        (await client.InvokeAsync<OnlineUserDto[]>("GetUsers")).Single(u => u.Id == other.Id);

    [Theory]
    [InlineData(null)]
    [InlineData("garbage")]
    public async Task The_hub_requires_a_valid_token(string? token)
    {
        await using var connection = HubClient.Build(api, token);
        var ex = await Assert.ThrowsAnyAsync<HttpRequestException>(() => connection.StartAsync(Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public async Task A_token_for_a_deleted_account_cannot_connect()
    {
        var user = await api.CreateUserAsync();
        await api.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync(Ct));

        await using var connection = HubClient.Build(api, user.Token);
        await connection.StartAsync(Ct); // the handshake itself succeeds; the server then drops the connection
        await Assert.ThrowsAnyAsync<Exception>(() => connection.InvokeAsync<OnlineUserDto[]>("GetUsers", Ct));
    }

    [Fact]
    public async Task A_message_reaches_every_tab_of_both_users_and_nobody_else()
    {
        var (ann, bob, eve) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"), await api.CreateUserAsync("eve"));
        await using var ann1 = await api.ConnectAsync(ann);
        await using var ann2 = await api.ConnectAsync(ann);
        await using var bob1 = await api.ConnectAsync(bob);
        await using var bob2 = await api.ConnectAsync(bob);
        await using var eve1 = await api.ConnectAsync(eve);

        var sent = await ann1.SendAsync(bob, "  hello  ");

        Assert.Equal("hello", sent.Content);
        Assert.Equal(ann.Id, sent.SenderId);
        foreach (var tab in new[] { ann1, ann2, bob1, bob2 }) await tab.ExpectAsync("ReceiveNewMessage", sent);
        Assert.Empty(await eve1.ReceivedAsync("ReceiveNewMessage"));
    }

    [Fact]
    public async Task Invalid_messages_are_rejected()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var tab = await api.ConnectAsync(ann);
        static MessageRequestDto Request(string to, string content, Guid? id = null) => new(to, content, id ?? Guid.NewGuid());

        await tab.AssertRejectedAsync("Message cannot be empty.", "SendMessage", Request(bob.Id, "  \n "));
        await tab.AssertRejectedAsync("Message cannot exceed 4000 characters.", "SendMessage", Request(bob.Id, new string('x', 4001)));
        await tab.AssertRejectedAsync("Message id is required.", "SendMessage", Request(bob.Id, "hi", Guid.Empty));
        await tab.AssertRejectedAsync("Invalid recipient.", "SendMessage", Request(ann.Id, "hi"));
        await tab.AssertRejectedAsync("Recipient not found.", "SendMessage", Request("nobody", "hi"));
        Assert.Equal(4000, (await tab.SendAsync(bob, new string('x', 4000))).Content.Length);
    }

    [Fact]
    public async Task Concurrent_retries_store_and_deliver_a_message_once()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        var tabs = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => api.ConnectAsync(ann)));
        await using var bobTab = await api.ConnectAsync(bob);
        var id = Guid.NewGuid();

        var results = await Task.WhenAll(tabs.Select(t => t.SendAsync(bob, "once", id)));

        Assert.Single(results.Distinct());
        Assert.Single(await bobTab.ReceivedAsync("ReceiveNewMessage"));
        Assert.Equal(1, await api.WithDbAsync(db => db.Messages.CountAsync(m => m.ClientMessageId == id, Ct)));
        foreach (var tab in tabs) await tab.DisposeAsync();
    }

    [Fact]
    public async Task A_message_id_cannot_be_reused_for_someone_else()
    {
        var (ann, bob, cat) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"), await api.CreateUserAsync("cat"));
        await using var tab = await api.ConnectAsync(ann);
        var id = Guid.NewGuid();
        await tab.SendAsync(bob, "for bob", id);

        await tab.AssertRejectedAsync("Message id already used.", "SendMessage", new MessageRequestDto(cat.Id, "for cat", id));
    }

    [Fact]
    public async Task Paging_returns_every_message_once_even_while_new_ones_arrive()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await api.WithDbAsync(async db =>
        {
            db.Messages.AddRange(Enumerable.Range(0, 65).Select(i => new Message
            {
                ClientMessageId = Guid.NewGuid(),
                SenderId = i % 2 == 0 ? ann.Id : bob.Id,
                ReceiverId = i % 2 == 0 ? bob.Id : ann.Id,
                Content = $"m{i}",
                CreatedDate = start.AddSeconds(i / 20), // ties: pages end in the middle of a shared timestamp
            }));
            await db.SaveChangesAsync(Ct);
        });
        await using var tab = await api.ConnectAsync(ann);

        var page = await tab.InvokeAsync<MessagePageDto>("LoadMessages", bob.Id, null);
        Assert.Equal(30, page.Items.Count);
        await tab.SendAsync(bob, "arrived while scrolling");

        var all = page.Items.ToList();
        while (page.NextCursor is not null)
        {
            page = await tab.InvokeAsync<MessagePageDto>("LoadMessages", bob.Id, page.NextCursor);
            all.InsertRange(0, page.Items);
        }

        Assert.Equal(65, all.Select(m => m.Id).Distinct().Count());
        Assert.Equal(all.OrderBy(m => m.CreatedDate).ThenBy(m => m.Id).Select(m => m.Id), all.Select(m => m.Id));
        await tab.AssertRejectedAsync("Invalid cursor.", "LoadMessages", bob.Id, "garbage");
    }

    [Fact]
    public async Task Nobody_can_read_or_mark_another_pairs_messages()
    {
        var (ann, bob, eve) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"), await api.CreateUserAsync("eve"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var eveTab = await api.ConnectAsync(eve);
        var secret = await annTab.SendAsync(bob, "secret");

        foreach (var user in new[] { ann, bob })
        {
            Assert.Empty((await eveTab.InvokeAsync<MessagePageDto>("LoadMessages", user.Id, null)).Items);
            await eveTab.InvokeAsync("MarkConversationRead", user.Id);
        }

        Assert.False(await api.WithDbAsync(db => db.Messages.Where(m => m.Id == secret.Id).Select(m => m.IsRead).SingleAsync(Ct)));
    }

    [Fact]
    public async Task Unread_counts_are_per_sender_and_cleared_only_by_marking_as_read()
    {
        var (ann, bob, cat) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"), await api.CreateUserAsync("cat"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var catTab = await api.ConnectAsync(cat);
        await annTab.SendAsync(bob, "1");
        await annTab.SendAsync(bob, "2");
        await catTab.SendAsync(bob, "3");
        await using var bob1 = await api.ConnectAsync(bob);
        await using var bob2 = await api.ConnectAsync(bob);

        await bob1.InvokeAsync<MessagePageDto>("LoadMessages", ann.Id, null); // loading is not reading
        Assert.Equal(2, (await ContactAsync(bob1, ann)).UnreadCount);
        Assert.Equal(1, (await ContactAsync(bob1, cat)).UnreadCount);
        Assert.Equal(0, (await ContactAsync(annTab, bob)).UnreadCount);

        await bob1.InvokeAsync("MarkConversationRead", ann.Id);

        await annTab.ExpectAsync("MessagesRead", bob.Id, ann.Id); // read receipt
        await bob2.ExpectAsync("MessagesRead", bob.Id, ann.Id);   // clears the other tab's badge
        Assert.Equal(0, (await ContactAsync(bob1, ann)).UnreadCount);
        Assert.Equal(1, (await ContactAsync(bob1, cat)).UnreadCount);
        Assert.Empty(await catTab.ReceivedAsync("MessagesRead"));
    }

    [Fact]
    public async Task Presence_changes_only_with_the_first_and_last_tab()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        Assert.False((await ContactAsync(annTab, bob)).IsOnline);

        var bob1 = await api.ConnectAsync(bob);
        var bob2 = await api.ConnectAsync(bob);
        Assert.True((await ContactAsync(annTab, bob)).IsOnline);

        await bob1.DisposeAsync();
        await bob2.DisposeAsync();
        await annTab.ExpectAsync("UserOffline", bob.Id);

        Assert.Single(await annTab.ReceivedAsync("UserOnline"), e => (string)e.Args[0]! == bob.Id);
        Assert.Single(await annTab.ReceivedAsync("UserOffline"), e => (string)e.Args[0]! == bob.Id);
        Assert.False((await ContactAsync(annTab, bob)).IsOnline);
    }

    [Fact]
    public async Task Messages_sent_while_offline_are_there_after_reconnecting()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        await (await api.ConnectAsync(bob)).DisposeAsync();
        await annTab.ExpectAsync("UserOffline", bob.Id);

        var missed = await annTab.SendAsync(bob, "are you there?");

        await using var bobTab = await api.ConnectAsync(bob);
        Assert.Equal(1, (await ContactAsync(bobTab, ann)).UnreadCount);
        Assert.Equal([missed], (await bobTab.InvokeAsync<MessagePageDto>("LoadMessages", ann.Id, null)).Items);
    }

    [Fact]
    public async Task Typing_is_shown_only_to_the_recipient()
    {
        var (ann, bob, eve) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"), await api.CreateUserAsync("eve"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);
        await using var eveTab = await api.ConnectAsync(eve);

        await annTab.InvokeAsync("NotifyTyping", bob.Id);

        await bobTab.ExpectAsync("UserTyping", ann.Id);
        Assert.Empty(await eveTab.ReceivedAsync("UserTyping"));
    }

    [Fact]
    public async Task Flooding_is_throttled_across_all_of_a_users_tabs()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var tab1 = await api.ConnectAsync(ann);
        await using var tab2 = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);

        var rejected = 0;
        await Task.WhenAll(Enumerable.Range(0, 200).Select(async _ =>
        {
            try
            {
                await tab1.InvokeAsync("NotifyTyping", bob.Id);
            }
            catch (HubException e)
            {
                Assert.EndsWith("Too many requests. Slow down.", e.Message);
                Interlocked.Increment(ref rejected);
            }
        }));
        Assert.NotEqual(0, rejected);

        // A second tab brings no fresh burst: a full allowance would let all 30 of these through.
        var results = await Task.WhenAll(Enumerable.Range(0, 30).Select(async _ =>
        {
            try { await tab2.InvokeAsync("NotifyTyping", bob.Id); return true; }
            catch (HubException) { return false; }
        }));
        Assert.Contains(false, results);

        await bobTab.InvokeAsync("NotifyTyping", ann.Id); // other users are unaffected
    }
}
