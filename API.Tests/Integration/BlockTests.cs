using API.DTOs;
using API.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace API.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class BlockTests(ApiFixture api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<OnlineUserDto> SeesAsync(HubClient client, TestUser other) =>
        (await client.InvokeAsync<OnlineUserDto[]>("GetUsers")).Single(u => u.Id == other.Id);

    [Fact]
    public async Task Blocking_stops_messages_both_ways_and_unblocking_restores_them()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);
        await bobTab.SendAsync(ann, "before");

        await annTab.InvokeAsync("BlockUser", bob.Id);

        var toAnn = new MessageRequestDto(ann.Id, "let me in", Guid.NewGuid());
        var toBob = new MessageRequestDto(bob.Id, "hi", Guid.NewGuid());
        await bobTab.AssertRejectedAsync("This person can't receive your messages.", "SendMessage", toAnn);
        await annTab.AssertRejectedAsync("You blocked this person. Unblock them to send messages.", "SendMessage", toBob);
        Assert.Single(await annTab.ReceivedAsync("ReceiveNewMessage")); // "before" only
        Assert.Single((await bobTab.InvokeAsync<MessagePageDto>("LoadMessages", ann.Id, null)).Items); // history stays

        await annTab.InvokeAsync("UnblockUser", bob.Id);

        // Refused messages weren't stored, so retrying the same one now works.
        await bobTab.InvokeAsync<MessageResponseDto>("SendMessage", toAnn);
        await annTab.InvokeAsync<MessageResponseDto>("SendMessage", toBob);
        Assert.Equal(2, (await annTab.ReceivedAsync("ReceiveNewMessage")).Count(e => ((MessageResponseDto)e.Args[0]!).SenderId == bob.Id));
    }

    [Fact]
    public async Task Both_look_offline_to_each_other_and_only_the_blocker_knows_why()
    {
        var (ann, bob, cat) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"), await api.CreateUserAsync("cat"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var annTab2 = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);
        await using var catTab = await api.ConnectAsync(cat);

        await annTab.InvokeAsync("BlockUser", bob.Id);

        await annTab2.ExpectAsync("BlockChanged", bob.Id, true);
        await annTab2.ExpectAsync("UserOffline", bob.Id);
        await bobTab.ExpectAsync("UserOffline", ann.Id);
        Assert.Empty(await bobTab.ReceivedAsync("BlockChanged"));
        var (bobSeenByAnn, annSeenByBob) = (await SeesAsync(annTab, bob), await SeesAsync(bobTab, ann));
        Assert.Equal((false, true), (bobSeenByAnn.IsOnline, bobSeenByAnn.IsBlocked));
        Assert.Equal((false, false), (annSeenByBob.IsOnline, annSeenByBob.IsBlocked));
        Assert.True((await SeesAsync(catTab, ann)).IsOnline);
        Assert.Empty(await catTab.ReceivedAsync("UserOffline"));
    }

    [Fact]
    public async Task Coming_and_going_is_hidden_from_someone_you_blocked()
    {
        var (ann, bob, cat) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"), await api.CreateUserAsync("cat"));
        await using var bobTab = await api.ConnectAsync(bob);
        await using var catTab = await api.ConnectAsync(cat);
        await bobTab.InvokeAsync("BlockUser", ann.Id);

        await using (await api.ConnectAsync(ann))
        {
            await catTab.ExpectAsync("UserOnline", ann.Id);
        }
        await catTab.ExpectAsync("UserOffline", ann.Id);

        Assert.DoesNotContain(await bobTab.ReceivedAsync("UserOnline"), e => (string)e.Args[0]! == ann.Id);
        Assert.Single(await bobTab.ReceivedAsync("UserOffline"), e => (string)e.Args[0]! == ann.Id); // from blocking itself
    }

    [Fact]
    public async Task Calls_and_typing_are_stopped_without_giving_the_block_away()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);
        await annTab.InvokeAsync("BlockUser", bob.Id);

        await bobTab.AssertRejectedAsync("User is offline.", "CallUser", ann.Id, "audio"); // same words as when she really is
        await annTab.AssertRejectedAsync("You blocked this person. Unblock them to call.", "CallUser", bob.Id, "audio");
        await bobTab.InvokeAsync("NotifyTyping", ann.Id);

        Assert.Empty(await annTab.ReceivedAsync("IncomingCall"));
        Assert.Empty(await annTab.ReceivedAsync("UserTyping"));

        // Neither refused call left anyone "busy".
        await annTab.InvokeAsync("UnblockUser", bob.Id);
        await bobTab.InvokeAsync<Guid>("CallUser", ann.Id, "audio");
        await annTab.ExpectAsync<IncomingCallDto>("IncomingCall");
    }

    [Fact]
    public async Task Blocking_ends_a_call_in_progress()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);
        var callId = await annTab.InvokeAsync<Guid>("CallUser", bob.Id, "audio");
        await bobTab.ExpectAsync<IncomingCallDto>("IncomingCall");
        await bobTab.InvokeAsync("AcceptCall", callId);

        await bobTab.InvokeAsync("BlockUser", ann.Id);

        await annTab.ExpectAsync("CallEnded", callId, "ended");
        await bobTab.ExpectAsync("CallEnded", callId, "ended");
        await annTab.AssertRejectedAsync("You are not in this call.", "SendOffer", callId, "sdp");
    }

    [Theory]
    [InlineData(true, "ended", "cancelled")]
    [InlineData(false, "rejected", "answered-elsewhere")]
    public async Task Blocking_while_it_rings_looks_like_a_cancel_or_decline(bool byCaller, string callerSees, string calleeSees)
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);
        var callId = await annTab.InvokeAsync<Guid>("CallUser", bob.Id, "audio");

        await (byCaller ? annTab.InvokeAsync("BlockUser", bob.Id) : bobTab.InvokeAsync("BlockUser", ann.Id));

        await annTab.ExpectAsync("CallEnded", callId, callerSees);
        await bobTab.ExpectAsync("CallEnded", callId, calleeSees);
    }

    [Fact]
    public async Task When_both_blocked_each_other_one_unblocking_is_not_enough()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var bobTab = await api.ConnectAsync(bob); // first, so Ann gets no event for him coming online
        await using var annTab = await api.ConnectAsync(ann);
        await annTab.InvokeAsync("BlockUser", bob.Id);
        await annTab.InvokeAsync("BlockUser", bob.Id); // harmless twice
        await bobTab.InvokeAsync("BlockUser", ann.Id);

        await annTab.InvokeAsync("UnblockUser", bob.Id);

        Assert.DoesNotContain(await annTab.ReceivedAsync("UserOnline"), e => (string)e.Args[0]! == bob.Id);
        await annTab.AssertRejectedAsync("This person can't receive your messages.", "SendMessage", new MessageRequestDto(bob.Id, "hi", Guid.NewGuid()));

        await bobTab.InvokeAsync("UnblockUser", ann.Id);
        await annTab.ExpectAsync("UserOnline", bob.Id);
        Assert.Equal(2, (await bobTab.ReceivedAsync("UserOnline")).Count(e => (string)e.Args[0]! == ann.Id)); // connecting, then this
        await annTab.SendAsync(bob, "friends again");
    }

    [Fact]
    public async Task Reading_old_messages_sends_no_receipt_to_someone_you_blocked()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var annTab2 = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);
        await bobTab.SendAsync(ann, "unread");
        await annTab.InvokeAsync("BlockUser", bob.Id);
        Assert.Equal(0, (await SeesAsync(annTab, bob)).UnreadCount);

        await annTab.InvokeAsync("MarkConversationRead", bob.Id);

        await annTab2.ExpectAsync("MessagesRead", ann.Id, bob.Id);
        Assert.Empty(await bobTab.ReceivedAsync("MessagesRead"));
    }

    [Fact]
    public async Task Invalid_targets_are_refused_and_unblocking_a_stranger_does_nothing()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);

        await annTab.AssertRejectedAsync("Invalid user.", "BlockUser", ann.Id);
        await annTab.AssertRejectedAsync("User not found.", "BlockUser", "nobody");
        await bobTab.InvokeAsync("BlockUser", ann.Id);
        await annTab.InvokeAsync("UnblockUser", bob.Id); // can't lift his block

        Assert.Empty(await annTab.ReceivedAsync("BlockChanged"));
        Assert.Equal(1, await api.WithDbAsync(db => db.Blocks.CountAsync(b => b.BlockerId == bob.Id, Ct)));
    }
}
