using System.Net;
using System.Net.Http.Json;
using API.Common;
using API.DTOs;
using API.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;

namespace API.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class SettingsTests(ApiFixture api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient ClientFor(string? cookie)
    {
        var http = api.CreateApiClient(handleCookies: false);
        if (cookie is not null) http.DefaultRequestHeaders.Add("Cookie", cookie);
        return http;
    }

    private async Task<HttpStatusCode> MeAsync(string cookie) =>
        (await ClientFor(cookie).GetAsync("/api/account/me", Ct)).StatusCode;

    private static async Task<SettingsDto> ReadSettingsAsync(HttpResponseMessage response) =>
        (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Response<SettingsDto>>(Ct))!.Data!;

    [Fact]
    public async Task Hiding_the_ip_gives_that_user_relayed_calls_only()
    {
        var (ann, bob) = (await api.CreateUserAsync("ann"), await api.CreateUserAsync("bob"));
        await using var annTab = await api.ConnectAsync(ann);
        await using var bobTab = await api.ConnectAsync(bob);
        Assert.Equal("all", (await annTab.InvokeAsync<RtcConfigDto>("GetRtcConfig")).IceTransportPolicy);
        Assert.Equal(new SettingsDto(false, true, true, true), await ReadSettingsAsync(await ClientFor(ann.Cookie).GetAsync("/api/settings", Ct)));

        await ReadSettingsAsync(await ClientFor(ann.Cookie).PatchAsJsonAsync("/api/settings", new UpdateSettingsDto(true), Ct));

        // Applies to tabs that were already open.
        var config = await annTab.InvokeAsync<RtcConfigDto>("GetRtcConfig");
        Assert.Equal("relay", config.IceTransportPolicy);
        Assert.All(config.IceServers.SelectMany(s => s.Urls), url => Assert.StartsWith("turn:", url));
        Assert.True((await ReadSettingsAsync(await ClientFor(ann.Cookie).GetAsync("/api/settings", Ct))).HideIpInCalls);
        Assert.Equal("all", (await bobTab.InvokeAsync<RtcConfigDto>("GetRtcConfig")).IceTransportPolicy);
    }

    [Fact]
    public async Task Without_a_relay_hiding_the_ip_fails_instead_of_exposing_it()
    {
        await using var noRelay = api.WithWebHostBuilder(b => b.UseSetting("WebRtc:TurnUrls", ""));
        var ann = await api.CreateUserAsync("ann");
        var http = noRelay.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        http.DefaultRequestHeaders.Add("Origin", ApiFixture.Origin);
        var login = await http.PostAsJsonAsync("/api/account/login", new LoginDto(ann.UserName, ApiFixture.Password), Ct);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie")).Split(';')[0];
        http.DefaultRequestHeaders.Add("Cookie", cookie);

        Assert.Equal(HttpStatusCode.BadRequest, (await http.PatchAsJsonAsync("/api/settings", new UpdateSettingsDto(true), Ct)).StatusCode);

        // Turned on earlier, and the relay was removed since.
        await api.WithDbAsync(db => db.Users.Where(u => u.Id == ann.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.HideIpInCalls, true), Ct));
        var bob = await api.CreateUserAsync("bob");
        var bobLogin = await http.PostAsJsonAsync("/api/account/login", new LoginDto(bob.UserName, ApiFixture.Password), Ct);
        // That request carried Ann's cookie, which ended her session: sign her in again.
        http.DefaultRequestHeaders.Remove("Cookie");
        var annLogin = await http.PostAsJsonAsync("/api/account/login", new LoginDto(ann.UserName, ApiFixture.Password), Ct);

        await using var bobTab = HubClient.Build(noRelay, Assert.Single(bobLogin.Headers.GetValues("Set-Cookie")).Split(';')[0]);
        await using var annTab = HubClient.Build(noRelay, Assert.Single(annLogin.Headers.GetValues("Set-Cookie")).Split(';')[0]);
        await bobTab.StartAsync(Ct);
        await bobTab.InvokeAsync<RtcConfigDto>("GetRtcConfig", Ct);
        await annTab.StartAsync(Ct);

        var config = await Assert.ThrowsAsync<HubException>(() => annTab.InvokeAsync<RtcConfigDto>("GetRtcConfig", Ct));
        var call = await Assert.ThrowsAsync<HubException>(() => annTab.InvokeAsync<Guid>("CallUser", bob.Id, "audio", Ct));
        Assert.Contains("relay isn't available", config.Message);
        Assert.Contains("relay isn't available", call.Message);
    }

    [Fact]
    public async Task Changing_the_password_signs_out_every_other_device()
    {
        var user = await api.CreateUserAsync();
        var otherDevice = await api.LoginAsync(user.UserName);
        await using var otherTab = await api.ConnectAsync(user with { Cookie = otherDevice });
        var newPassword = $"Bb2!{Guid.NewGuid():N}";

        var changed = await ClientFor(user.Cookie).PostAsJsonAsync("/api/settings/password", new ChangePasswordDto(ApiFixture.Password, newPassword), Ct);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        await otherTab.ClosedAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(otherDevice));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(user.Cookie));

        var oldLogin = await ClientFor(null).PostAsJsonAsync("/api/account/login", new LoginDto(user.UserName, ApiFixture.Password), Ct);
        var newLogin = await ClientFor(null).PostAsJsonAsync("/api/account/login", new LoginDto(user.UserName, newPassword), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Fact]
    public async Task A_refused_password_change_changes_nothing()
    {
        var user = await api.CreateUserAsync();
        var otherDevice = await api.LoginAsync(user.UserName);

        foreach (var dto in new[] { new ChangePasswordDto("wrong", $"Bb2!{Guid.NewGuid():N}"), new ChangePasswordDto(ApiFixture.Password, "weak") })
            Assert.Equal(HttpStatusCode.BadRequest, (await ClientFor(user.Cookie).PostAsJsonAsync("/api/settings/password", dto, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, await MeAsync(otherDevice));
        await api.LoginAsync(user.UserName); // the old password still works
    }

    [Fact]
    public async Task Logging_out_other_devices_leaves_this_one_and_other_users_alone()
    {
        var (user, stranger) = (await api.CreateUserAsync(), await api.CreateUserAsync());
        var otherDevice = await api.LoginAsync(user.UserName);

        (await ClientFor(user.Cookie).PostAsync("/api/settings/logout-others", null, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(otherDevice));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(user.Cookie));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(stranger.Cookie));
    }

    [Fact]
    public async Task Settings_need_a_login()
    {
        var http = ClientFor(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/settings", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PatchAsJsonAsync("/api/settings", new UpdateSettingsDto(false), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/settings/password", new ChangePasswordDto("a", "b"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync("/api/settings/logout-others", null, Ct)).StatusCode);
    }
}
