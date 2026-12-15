using System.Net.Http.Json;
using API.DTOs;
using API.Tests.Infrastructure;

namespace API.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class PrivacyTests(ApiFixture api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task SetAsync(TestUser user, UpdateSettingsDto settings)
    {
        var http = api.CreateApiClient(handleCookies: false);
        http.DefaultRequestHeaders.Add("Cookie", user.Cookie);
        (await http.PatchAsJsonAsync("/api/settings", settings, Ct)).EnsureSuccessStatusCode();
    }

    private static async Task<bool?> SeesOnlineAsync(HubClient client, TestUser other) =>
        (await client.InvokeAsync<OnlineUserDto[]>("GetUsers")).Single(u => u.Id == other.Id).IsOnline;

    private static async Task<int> CountAsync(HubClient client, string name, TestUser about) =>
        (await client.ReceivedAsync(name)).Count(e => (string)e.Args[0]! == about.Id);

    private static async Task<bool> HasReceiptAsync(HubClient sender, TestUser receiver) =>
        (await sender.InvokeAsync<MessagePageDto>("LoadMessages", receiver.Id, null)).Items.Last().IsRead;

    [Fact]
    public async Task Hiding_online_status_works_both_ways_and_at_once()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);

        await SetAsync(ann, new UpdateSettingsDto(ShowOnlineStatus: false));

        await bobTab.ExpectAsync("UserOffline", ann.Id);
        Assert.Single(await annTab.ReceivedAsync("UsersChanged"));
        Assert.Equal(0, await CountAsync(annTab, "UserOffline", ann));
        Assert.False(await SeesOnlineAsync(bobTab, ann)); // just "offline": nothing says it is hidden
        Assert.Null(await SeesOnlineAsync(annTab, bob));

        var onlineEvents = await CountAsync(bobTab, "UserOnline", ann);
        await SetAsync(ann, new UpdateSettingsDto(ShowOnlineStatus: true));

        Assert.Equal(onlineEvents + 1, await CountAsync(bobTab, "UserOnline", ann));
        Assert.True(await SeesOnlineAsync(bobTab, ann));
        Assert.True(await SeesOnlineAsync(annTab, bob));
    }

    [Fact]
    public async Task While_hidden_no_presence_event_goes_out_or_comes_in()
    {
        var (ann, bob, cat) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"), await api.CreateUserAsync("cat"));
        await SetAsync(ann, new UpdateSettingsDto(ShowOnlineStatus: false));
        await using var catTab = await api.ConnectAsync(cat);

        await using (var annTab = await api.ConnectAsync(ann))
        {
            await using (await api.ConnectAsync(bob)) await catTab.ExpectAsync("UserOnline", bob.Id);
            await catTab.ExpectAsync("UserOffline", bob.Id);
            await annTab.InvokeAsync("NotifyTyping", cat.Id);

            Assert.Equal(0, await CountAsync(annTab, "UserOnline", bob));
            Assert.Equal(0, await CountAsync(annTab, "UserOffline", bob));
        }

        // Bob connecting again proves the server has moved past Ann's disconnect.
        await using var bobTab = await api.ConnectAsync(bob);
        Assert.Equal(0, await CountAsync(catTab, "UserOnline", ann));
        Assert.Equal(0, await CountAsync(catTab, "UserOffline", ann));
        Assert.Equal(0, await CountAsync(catTab, "UserTyping", ann));
    }

    [Fact]
    public async Task Someone_hidden_can_still_be_called_and_messaged()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await SetAsync(ann, new UpdateSettingsDto(ShowOnlineStatus: false));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);

        await bobTab.SendAsync(ann, "hi");
        await bobTab.InvokeAsync<Guid>("CallUser", ann.Id, "audio");

        await annTab.ExpectAsync<MessageResponseDto>("ReceiveNewMessage");
        await annTab.ExpectAsync<IncomingCallDto>("IncomingCall");
    }

    [Fact]
    public async Task Unblocking_does_not_reveal_a_hidden_status()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await SetAsync(ann, new UpdateSettingsDto(ShowOnlineStatus: false));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);

        await bobTab.InvokeAsync("BlockUser", ann.Id);
        await bobTab.InvokeAsync("UnblockUser", ann.Id);

        Assert.Equal(0, await CountAsync(bobTab, "UserOnline", ann));
        Assert.Equal(0, await CountAsync(annTab, "UserOnline", bob));
    }

    [Theory]
    [InlineData(false, true)] // the reader turned receipts off
    [InlineData(true, false)] // the sender did, so gets none either
    public async Task Without_receipts_reading_stays_private_even_after_turning_them_on_again(bool readerSends, bool senderSends)
    {
        var (reader, sender) = (await api.CreateUserAsync("reader"), await api.CreateUserAsync("sender"));
        await SetAsync(reader, new UpdateSettingsDto(SendReadReceipts: readerSends));
        await SetAsync(sender, new UpdateSettingsDto(SendReadReceipts: senderSends));
        await using var readerTab = await api.ConnectAsync(reader);
        await using var readerTab2 = await api.ConnectAsync(reader);
        await using var senderTab = await api.ConnectAsync(sender);
        await senderTab.SendAsync(reader, "seen?");

        await readerTab.InvokeAsync("MarkConversationRead", sender.Id);

        await readerTab2.ExpectAsync("MessagesRead", reader.Id, sender.Id); // own badge still clears everywhere
        Assert.Empty(await senderTab.ReceivedAsync("MessagesRead"));
        Assert.True((await readerTab.InvokeAsync<MessagePageDto>("LoadMessages", sender.Id, null)).Items.Single().IsRead);

        await SetAsync(reader, new UpdateSettingsDto(SendReadReceipts: true));
        await SetAsync(sender, new UpdateSettingsDto(SendReadReceipts: true));
        await readerTab.InvokeAsync("MarkConversationRead", sender.Id); // nothing new to read
        Assert.False(await HasReceiptAsync(senderTab, reader));

        await senderTab.SendAsync(reader, "and now?");
        await readerTab.InvokeAsync("MarkConversationRead", sender.Id);
        await senderTab.ExpectAsync("MessagesRead", reader.Id, sender.Id);
        // Like the sender's screen: a receipt means everything up to here was seen.
        Assert.All((await senderTab.InvokeAsync<MessagePageDto>("LoadMessages", reader.Id, null)).Items, m => Assert.True(m.IsRead));
    }

    [Fact]
    public async Task Reading_after_blocking_leaves_no_trace_for_the_sender()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);
        await bobTab.SendAsync(ann, "hello?");
        await annTab.InvokeAsync("BlockUser", bob.Id);

        await annTab.InvokeAsync("MarkConversationRead", bob.Id);

        Assert.False(await HasReceiptAsync(bobTab, ann));
    }

    [Fact]
    public async Task Changing_one_setting_leaves_the_others_alone()
    {
        var ann = await api.CreateUserAsync("ann");
        await SetAsync(ann, new UpdateSettingsDto(ShowOnlineStatus: false));
        await SetAsync(ann, new UpdateSettingsDto(SendReadReceipts: false));

        var user = await api.WithDbAsync(db => db.Users.FindAsync([ann.Id], Ct).AsTask());
        Assert.Equal((false, false, false), (user!.ShowOnlineStatus, user.SendReadReceipts, user.HideIpInCalls));
    }
}
