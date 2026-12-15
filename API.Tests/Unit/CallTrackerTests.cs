using API.Services.Calls;
using Microsoft.Extensions.Time.Testing;

namespace API.Tests.Unit;

public sealed class CallTrackerTests
{
    private readonly FakeTimeProvider _clock = new();
    private readonly CallTracker _tracker;

    public CallTrackerTests() => _tracker = new CallTracker(_clock);

    private CallSession NewCall(string caller, string callee) =>
        new(Guid.NewGuid(), caller, $"{caller}-tab", callee, CallKinds.Audio, _clock.GetUtcNow());

    private CallSession Start(string caller, string callee)
    {
        var call = NewCall(caller, callee);
        Assert.Equal(CallStartResult.Started, _tracker.TryStart(call));
        return call;
    }

    [Theory]
    [InlineData("ann", "cat", CallStartResult.CallerBusy)] // ann is ringing bob
    [InlineData("bob", "cat", CallStartResult.CallerBusy)] // bob is being rung
    [InlineData("cat", "ann", CallStartResult.CalleeBusy)]
    [InlineData("cat", "bob", CallStartResult.CalleeBusy)]
    [InlineData("bob", "ann", CallStartResult.CallerBusy)] // both calling each other at once
    [InlineData("cat", "dan", CallStartResult.Started)]
    public void A_user_takes_part_in_one_call_at_a_time(string caller, string callee, CallStartResult expected)
    {
        Start("ann", "bob");
        Assert.Equal(expected, _tracker.TryStart(NewCall(caller, callee)));
    }

    [Fact]
    public void Only_one_of_many_simultaneous_calls_to_the_same_user_starts()
    {
        var started = 0;
        Parallel.For(0, 200, i =>
        {
            if (_tracker.TryStart(NewCall($"caller{i}", "bob")) == CallStartResult.Started) Interlocked.Increment(ref started);
        });
        Assert.Equal(1, started);
    }

    [Fact]
    public void Only_one_tab_can_accept()
    {
        var call = Start("ann", "bob");
        var accepted = 0;
        Parallel.For(0, 200, i =>
        {
            if (_tracker.TryAccept(call.Id, "bob", $"tab{i}") is not null) Interlocked.Increment(ref accepted);
        });
        Assert.Equal(1, accepted);
    }

    [Theory]
    [InlineData("ann")] // the caller can't answer their own call
    [InlineData("eve")]
    public void Only_the_callee_can_accept(string userId)
    {
        var call = Start("ann", "bob");
        Assert.Null(_tracker.TryAccept(call.Id, userId, "tab"));
        Assert.False(_tracker.Get(call.Id)!.IsAccepted);
    }

    [Fact]
    public void An_unanswered_call_expires()
    {
        var call = Start("ann", "bob");

        _clock.Advance(ICallTracker.RingTimeout);
        Assert.Equal(CallStartResult.CalleeBusy, _tracker.TryStart(NewCall("cat", "bob")));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(_tracker.TryAccept(call.Id, "bob", "tab"));
        Start("cat", "bob");
    }

    [Fact]
    public void An_accepted_call_never_expires()
    {
        var call = Start("ann", "bob");
        _tracker.TryAccept(call.Id, "bob", "bob-tab");

        _clock.Advance(TimeSpan.FromHours(5));

        Assert.Equal(CallStartResult.CalleeBusy, _tracker.TryStart(NewCall("cat", "bob")));
        Assert.NotNull(_tracker.Get(call.Id));
    }

    [Fact]
    public void Only_the_callee_can_decline_and_only_while_it_rings()
    {
        var call = Start("ann", "bob");
        Assert.Null(_tracker.TryReject(call.Id, "ann"));
        Assert.Null(_tracker.TryReject(call.Id, "eve"));

        _tracker.TryAccept(call.Id, "bob", "bob-tab");
        Assert.Null(_tracker.TryReject(call.Id, "bob"));
        Assert.NotNull(_tracker.Get(call.Id));
    }

    [Fact]
    public void Outsiders_cannot_remove_a_call()
    {
        var call = Start("ann", "bob");
        Assert.Null(_tracker.Remove(call.Id, "eve"));
        Assert.NotNull(_tracker.Remove(call.Id, "bob"));
        Assert.Null(_tracker.Remove(call.Id, "ann")); // already gone
    }

    [Fact]
    public void Closing_a_tab_ends_only_the_call_bound_to_it()
    {
        var call = Start("ann", "bob");
        _tracker.TryAccept(call.Id, "bob", "bob-tab1");

        Assert.Empty(_tracker.RemoveForConnection("bob", "bob-tab2", userWentOffline: false));
        Assert.Equal(call.Id, Assert.Single(_tracker.RemoveForConnection("bob", "bob-tab1", userWentOffline: false)).Id);
    }

    [Fact]
    public void A_ringing_call_survives_until_the_callee_closes_their_last_tab()
    {
        Start("ann", "bob");
        Assert.Empty(_tracker.RemoveForConnection("bob", "bob-tab1", userWentOffline: false));
        Assert.Single(_tracker.RemoveForConnection("bob", "bob-tab2", userWentOffline: true));
    }
}
