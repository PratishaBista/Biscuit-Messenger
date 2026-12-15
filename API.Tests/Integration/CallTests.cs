using System.Text.Json;
using API.DTOs;
using API.Tests.Infrastructure;

namespace API.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class CallTests(ApiFixture api)
{
    private const string NotInCall = "You are not in this call.";
    private const string NotAvailable = "This call is no longer available.";

    private static Task<Guid> RingAsync(HubClient caller, TestUser callee, string kind = "video") =>
        caller.InvokeAsync<Guid>("CallUser", callee.Id, kind);

    private static async Task<Guid> ConnectCallAsync(HubClient caller, HubClient callee, TestUser calleeUser)
    {
        var callId = await RingAsync(caller, calleeUser);
        await callee.InvokeAsync("AcceptCall", callId);
        await caller.ExpectAsync("CallAccepted", callId);
        return callId;
    }

    private async Task<(TestUser Ann, TestUser Bob)> PairAsync() =>
        (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));

    [Fact]
    public async Task Every_callee_tab_rings_and_answering_one_stops_the_others()
    {
        var (ann, bob) = await PairAsync();
        await using var caller = await api.ConnectAsync(ann);
        await using var callerOther = await api.ConnectAsync(ann);
        await using var bob1 = await api.ConnectAsync(bob);
        await using var bob2 = await api.ConnectAsync(bob);

        var callId = await RingAsync(caller, bob);
        foreach (var tab in new[] { bob1, bob2 })
        {
            var incoming = await tab.ExpectAsync<IncomingCallDto>("IncomingCall");
            Assert.Equal((callId, ann.Id, "video"), (incoming.CallId, incoming.Caller.Id, incoming.Kind));
        }

        await bob1.InvokeAsync("AcceptCall", callId);

        await caller.ExpectAsync("CallAccepted", callId);
        await bob2.ExpectAsync("CallEnded", callId, "answered-elsewhere");
        Assert.Empty(await bob1.ReceivedAsync("CallEnded"));
        Assert.Empty(await callerOther.ReceivedAsync("CallAccepted"));
        await bob2.AssertRejectedAsync(NotAvailable, "AcceptCall", callId);
    }

    [Fact]
    public async Task Signaling_is_relayed_between_the_two_tabs_in_the_call()
    {
        var (ann, bob) = await PairAsync();
        await using var caller = await api.ConnectAsync(ann);
        await using var callee = await api.ConnectAsync(bob);
        var callId = await ConnectCallAsync(caller, callee, bob);

        await caller.InvokeAsync("SendOffer", callId, "offer-sdp");
        await callee.ExpectAsync("ReceiveOffer", callId, "offer-sdp");
        await callee.InvokeAsync("SendAnswer", callId, "answer-sdp");
        await caller.ExpectAsync("ReceiveAnswer", callId, "answer-sdp");
        await caller.InvokeAsync("SendIceCandidate", callId, "from-caller");
        await callee.ExpectAsync("ReceiveIceCandidate", callId, "from-caller");
        await callee.InvokeAsync("SendIceCandidate", callId, "from-callee");
        await caller.ExpectAsync("ReceiveIceCandidate", callId, "from-callee");
    }

    [Fact]
    public async Task Outsiders_other_tabs_and_wrong_roles_cannot_inject_signaling()
    {
        var (ann, bob) = await PairAsync();
        var eve = await api.CreateUserAsync("eve");
        await using var caller = await api.ConnectAsync(ann);
        await using var callerOther = await api.ConnectAsync(ann);
        await using var callee = await api.ConnectAsync(bob);
        await using var eveTab = await api.ConnectAsync(eve);

        var callId = await RingAsync(caller, bob);
        await caller.AssertRejectedAsync(NotInCall, "SendOffer", callId, "too early");
        await eveTab.AssertRejectedAsync(NotAvailable, "AcceptCall", callId);
        await callee.InvokeAsync("AcceptCall", callId);

        foreach (var method in new[] { "SendOffer", "SendAnswer", "SendIceCandidate" })
            await eveTab.AssertRejectedAsync(NotInCall, method, callId, "evil");
        await callerOther.AssertRejectedAsync(NotInCall, "SendOffer", callId, "wrong tab");
        await callee.AssertRejectedAsync(NotInCall, "SendOffer", callId, "wrong role");
        await caller.AssertRejectedAsync(NotInCall, "SendAnswer", callId, "wrong role");
        await caller.AssertRejectedAsync("Invalid signaling payload.", "SendOffer", callId, new string('x', 20_001));
        await caller.AssertRejectedAsync("Invalid signaling payload.", "SendIceCandidate", callId, new string('x', 2_001));
        await eveTab.InvokeAsync("EndCall", callId); // silently ignored

        foreach (var tab in new[] { caller, callee })
            foreach (var name in new[] { "ReceiveOffer", "ReceiveAnswer", "ReceiveIceCandidate", "CallEnded" })
                Assert.Empty(await tab.ReceivedAsync(name));
    }

    [Fact]
    public async Task Invalid_offline_and_busy_targets_are_refused()
    {
        var (ann, bob) = await PairAsync();
        var (cat, dan) = (await api.CreateUserAsync("cat"), await api.CreateUserAsync("dan"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);
        await using var catTab = await api.ConnectAsync(cat);

        await annTab.AssertRejectedAsync("Invalid call type.", "CallUser", bob.Id, "hologram");
        await annTab.AssertRejectedAsync("Invalid call target.", "CallUser", ann.Id, "audio");
        await annTab.AssertRejectedAsync("User is offline.", "CallUser", dan.Id, "audio");

        var callId = await RingAsync(annTab, bob);
        await catTab.AssertRejectedAsync("User is busy.", "CallUser", bob.Id, "audio");
        await annTab.AssertRejectedAsync("You are already in a call.", "CallUser", cat.Id, "audio");

        await annTab.InvokeAsync("EndCall", callId);
        await RingAsync(catTab, bob); // free again
    }

    [Fact]
    public async Task Declining_tells_the_caller_and_stops_the_other_tabs()
    {
        var (ann, bob) = await PairAsync();
        await using var caller = await api.ConnectAsync(ann);
        await using var bob1 = await api.ConnectAsync(bob);
        await using var bob2 = await api.ConnectAsync(bob);
        var callId = await RingAsync(caller, bob);

        await bob1.InvokeAsync("RejectCall", callId);

        await caller.ExpectAsync("CallEnded", callId, "rejected");
        await bob2.ExpectAsync("CallEnded", callId, "answered-elsewhere");
    }

    [Fact]
    public async Task Declining_in_one_tab_does_not_hang_up_a_call_answered_in_another()
    {
        // Both tabs ring, and the user answers in one just before the other's Decline reaches the server.
        var (ann, bob) = await PairAsync();
        await using var caller = await api.ConnectAsync(ann);
        await using var bob1 = await api.ConnectAsync(bob);
        await using var bob2 = await api.ConnectAsync(bob);
        var callId = await ConnectCallAsync(caller, bob1, bob);

        await bob2.InvokeAsync("RejectCall", callId);

        Assert.Empty(await caller.ReceivedAsync("CallEnded"));
        Assert.Empty(await bob1.ReceivedAsync("CallEnded"));
        await caller.InvokeAsync("SendOffer", callId, "still connected");
        await bob1.ExpectAsync("ReceiveOffer", callId, "still connected");
    }

    [Fact]
    public async Task Cancelling_stops_the_ringing()
    {
        var (ann, bob) = await PairAsync();
        await using var caller = await api.ConnectAsync(ann);
        await using var callee = await api.ConnectAsync(bob);
        var callId = await RingAsync(caller, bob);

        await caller.InvokeAsync("EndCall", callId);

        await callee.ExpectAsync("CallEnded", callId, "cancelled");
        await callee.AssertRejectedAsync(NotAvailable, "AcceptCall", callId);
    }

    [Fact]
    public async Task Hanging_up_twice_is_harmless_and_late_candidates_are_ignored()
    {
        var (ann, bob) = await PairAsync();
        await using var caller = await api.ConnectAsync(ann);
        await using var callee = await api.ConnectAsync(bob);
        var callId = await ConnectCallAsync(caller, callee, bob);

        await caller.InvokeAsync("EndCall", callId);
        await callee.ExpectAsync("CallEnded", callId, "ended");
        await callee.InvokeAsync("EndCall", callId);
        await callee.InvokeAsync("SendIceCandidate", callId, "late");

        Assert.Empty(await caller.ReceivedAsync("CallEnded"));
        Assert.Empty(await caller.ReceivedAsync("ReceiveIceCandidate"));
    }

    [Fact]
    public async Task Closing_the_tab_in_the_call_ends_it_for_the_other_side()
    {
        var (ann, bob) = await PairAsync();
        await using var caller = await api.ConnectAsync(ann);
        var bob1 = await api.ConnectAsync(bob);
        var bob2 = await api.ConnectAsync(bob);
        var callId = await ConnectCallAsync(caller, bob1, bob);

        await bob2.DisposeAsync(); // not the tab in the call
        await caller.InvokeAsync("SendOffer", callId, "still here");
        await bob1.ExpectAsync("ReceiveOffer", callId, "still here");

        await bob1.DisposeAsync();
        await caller.ExpectAsync("CallEnded", callId, "disconnected");
    }

    [Fact]
    public async Task Closing_the_callers_tab_while_ringing_cancels_the_call()
    {
        var (ann, bob) = await PairAsync();
        var caller = await api.ConnectAsync(ann);
        await using var callee = await api.ConnectAsync(bob);
        var callId = await RingAsync(caller, bob);

        await caller.DisposeAsync();

        await callee.ExpectAsync("CallEnded", callId, "cancelled");
    }

    [Fact]
    public async Task Closing_the_callees_last_tab_while_ringing_ends_the_call()
    {
        var (ann, bob) = await PairAsync();
        await using var caller = await api.ConnectAsync(ann);
        var callee = await api.ConnectAsync(bob);
        var callId = await RingAsync(caller, bob);

        await callee.DisposeAsync();

        await caller.ExpectAsync("CallEnded", callId, "disconnected");
    }

    [Fact]
    public async Task A_burst_of_ice_candidates_arrives_in_order_and_leaves_the_chat_quota_alone()
    {
        var (ann, bob) = await PairAsync();
        await using var caller = await api.ConnectAsync(ann);
        await using var callee = await api.ConnectAsync(bob);
        var callId = await ConnectCallAsync(caller, callee, bob);

        await Task.WhenAll(Enumerable.Range(0, 90).Select(i => caller.InvokeAsync("SendIceCandidate", callId, $"c{i}")));
        await caller.SendAsync(bob, "chat still works");

        var received = await callee.ReceivedAsync("ReceiveIceCandidate");
        Assert.Equal(Enumerable.Range(0, 90).Select(i => $"c{i}"), received.Select(e => (string)e.Args[1]!));
    }

    [Fact]
    public async Task Ice_servers_carry_credentials_for_the_caller_but_never_the_secret()
    {
        var ann = await api.CreateUserAsync("ann");
        await using var tab = await api.ConnectAsync(ann);

        var config = await tab.InvokeAsync<RtcConfigDto>("GetRtcConfig");

        Assert.EndsWith($":{ann.Id}", config.IceServers.Single(s => s.Username is not null).Username);
        Assert.DoesNotContain(ApiFixture.TurnSecret, JsonSerializer.Serialize(config));
    }
}
