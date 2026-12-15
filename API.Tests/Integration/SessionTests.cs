using System.Net;
using System.Net.Http.Json;
using API.DTOs;
using API.Tests.Infrastructure;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;

namespace API.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class SessionTests(ApiFixture api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpStatusCode> SendAsync(HttpMethod method, string path, string? cookie, string? origin = ApiFixture.Origin)
    {
        var http = api.CreateApiClient(handleCookies: false);
        http.DefaultRequestHeaders.Remove("Origin");
        var request = new HttpRequestMessage(method, path);
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        if (origin is not null) request.Headers.Add("Origin", origin);
        return (await http.SendAsync(request, Ct)).StatusCode;
    }

    private Task<HttpStatusCode> MeAsync(string? cookie) => SendAsync(HttpMethod.Get, "/api/account/me", cookie);
    private Task<HttpStatusCode> LogoutAsync(string cookie) => SendAsync(HttpMethod.Post, "/api/account/logout", cookie);

    [Fact]
    public async Task The_cookie_is_out_of_reach_for_scripts_and_other_sites()
    {
        var user = await api.CreateUserAsync();
        var response = await api.CreateApiClient(handleCookies: false)
            .PostAsJsonAsync("/api/account/login", new LoginDto(user.UserName, ApiFixture.Password), Ct);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("__Host-session=", cookie);
        var attributes = cookie.ToLowerInvariant().Split("; ").Skip(1).ToList();
        Assert.Contains("httponly", attributes);
        Assert.Contains("secure", attributes);
        Assert.Contains("samesite=strict", attributes);
        Assert.Contains("path=/", attributes);
        Assert.DoesNotContain(attributes, a => a.StartsWith("domain"));

        // Nothing in the body could be used to sign in.
        var value = cookie.Split(';')[0].Split('=', 2)[1];
        Assert.DoesNotContain(value, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Logout_kills_the_session_even_for_a_stolen_copy_of_the_cookie()
    {
        var user = await api.CreateUserAsync();
        var otherDevice = await api.LoginAsync(user.UserName);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(user.Cookie));

        Assert.Equal(HttpStatusCode.OK, await LogoutAsync(user.Cookie));

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(user.Cookie));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(otherDevice));
    }

    [Fact]
    public async Task Logout_closes_that_sessions_open_connections_only()
    {
        var user = await api.CreateUserAsync();
        await using var tab1 = await api.ConnectAsync(user);
        await using var tab2 = await api.ConnectAsync(user);
        await using var otherDevice = await api.ConnectAsync(user with { Cookie = await api.LoginAsync(user.UserName) });

        await LogoutAsync(user.Cookie);

        await tab1.ClosedAsync();
        await tab2.ClosedAsync();
        await otherDevice.InvokeAsync<OnlineUserDto[]>("GetUsers"); // still works
    }

    [Fact]
    public async Task A_connection_can_ask_which_transport_it_uses()
    {
        await using var tab = await api.ConnectAsync(await api.CreateUserAsync());
        Assert.Equal("WebSockets", await tab.InvokeAsync<string>("GetTransport"));
    }

    [Fact]
    public async Task Logging_in_again_replaces_the_browsers_old_session()
    {
        var user = await api.CreateUserAsync();
        var http = api.CreateApiClient(handleCookies: false);
        http.DefaultRequestHeaders.Add("Cookie", user.Cookie);

        (await http.PostAsJsonAsync("/api/account/login", new LoginDto(user.UserName, ApiFixture.Password), Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(user.Cookie));
    }

    [Fact]
    public async Task Expired_sessions_are_refused_and_cleaned_up_at_the_next_login()
    {
        var user = await api.CreateUserAsync();
        await api.WithDbAsync(db => db.Sessions.Where(s => s.UserId == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresDate, DateTime.UtcNow.AddSeconds(-1)), Ct));

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(user.Cookie));

        await api.LoginAsync(user.UserName);
        Assert.Equal(1, await api.WithDbAsync(db => db.Sessions.CountAsync(s => s.UserId == user.Id, Ct)));
    }

    [Fact]
    public async Task Missing_tampered_and_orphaned_cookies_are_refused_everywhere()
    {
        var user = await api.CreateUserAsync();
        var deleted = await api.CreateUserAsync();
        await api.WithDbAsync(db => db.Users.Where(u => u.Id == deleted.Id).ExecuteDeleteAsync(Ct));
        var middle = user.Cookie.Length / 2;
        var tampered = user.Cookie[..middle] + (user.Cookie[middle] == 'A' ? 'B' : 'A') + user.Cookie[(middle + 1)..];

        foreach (var cookie in new[] { null, "__Host-session=garbage", tampered, deleted.Cookie })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(cookie));
            await AssertHubRefusesAsync(cookie, ApiFixture.Origin, HttpStatusCode.Unauthorized);
        }
    }

    [Theory]
    [InlineData("https://evil.test")]
    [InlineData("https://app.test.evil.test")]
    [InlineData("https://other.app.test")] // a sibling subdomain counts as same-site, so SameSite alone wouldn't stop it
    [InlineData("http://app.test")]
    [InlineData("null")]
    [InlineData(null)]
    public async Task Requests_from_other_origins_are_refused_even_with_a_valid_cookie(string? origin)
    {
        var user = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(HttpMethod.Post, "/api/account/logout", user.Cookie, origin));
        await AssertHubRefusesAsync(user.Cookie, origin, HttpStatusCode.Forbidden);

        Assert.Equal(HttpStatusCode.OK, await MeAsync(user.Cookie)); // not logged out
    }

    [Fact]
    public async Task A_websocket_cannot_skip_negotiation_to_avoid_the_origin_check()
    {
        var user = await api.CreateUserAsync();
        var uri = new Uri("wss://localhost/hubs/chat");

        async Task ConnectAsync(string origin)
        {
            var client = api.Server.CreateWebSocketClient();
            client.ConfigureRequest = r => { r.Headers.Cookie = user.Cookie; r.Headers.Origin = origin; };
            using var socket = await client.ConnectAsync(uri, Ct);
        }

        await ConnectAsync(ApiFixture.Origin);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => ConnectAsync("https://evil.test"));
        Assert.Contains("403", ex.Message);
    }

    private async Task AssertHubRefusesAsync(string? cookie, string? origin, HttpStatusCode expected)
    {
        await using var connection = HubClient.Build(api, cookie, origin);
        var ex = await Assert.ThrowsAnyAsync<HttpRequestException>(() => connection.StartAsync(Ct));
        Assert.Equal(expected, ex.StatusCode);
    }
}
