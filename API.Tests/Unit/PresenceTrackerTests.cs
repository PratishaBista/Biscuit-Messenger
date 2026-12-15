using API.Services.Presence;

namespace API.Tests.Unit;

public sealed class PresenceTrackerTests
{
    private readonly PresenceTracker _presence = new();

    [Fact]
    public void Only_the_first_and_last_tab_change_the_online_state()
    {
        Assert.True(_presence.UserConnected("ann", "tab1"));
        Assert.False(_presence.UserConnected("ann", "tab2"));
        Assert.Equal(["tab1", "tab2"], _presence.GetConnectionIds("ann").Order());

        Assert.False(_presence.UserDisconnected("ann", "tab1"));
        Assert.True(_presence.IsOnline("ann"));
        Assert.True(_presence.UserDisconnected("ann", "tab2"));
        Assert.False(_presence.IsOnline("ann"));
        Assert.Empty(_presence.GetConnectionIds("ann"));
    }

    [Fact]
    public void Disconnecting_an_unknown_connection_changes_nothing()
    {
        _presence.UserConnected("ann", "tab1");
        Assert.False(_presence.UserDisconnected("ann", "other"));
        Assert.False(_presence.UserDisconnected("bob", "tab1"));
        Assert.True(_presence.IsOnline("ann"));
    }

    [Fact]
    public void Concurrent_connects_report_coming_online_once()
    {
        var cameOnline = 0;
        Parallel.For(0, 500, i =>
        {
            if (_presence.UserConnected("ann", $"tab{i}")) Interlocked.Increment(ref cameOnline);
        });
        Assert.Equal(1, cameOnline);

        var wentOffline = 0;
        Parallel.For(0, 500, i =>
        {
            if (_presence.UserDisconnected("ann", $"tab{i}")) Interlocked.Increment(ref wentOffline);
        });
        Assert.Equal(1, wentOffline);
    }

    [Fact]
    public void The_online_list_is_a_snapshot()
    {
        _presence.UserConnected("ann", "tab1");
        var online = _presence.GetOnlineUserIds();
        _presence.UserDisconnected("ann", "tab1");
        Assert.Contains("ann", online);
    }
}
