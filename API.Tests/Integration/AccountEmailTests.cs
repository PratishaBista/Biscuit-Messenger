using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using API.Common;
using API.DTOs;
using API.Services.Email;
using API.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace API.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed partial class AccountEmailTests(ApiFixture api)
{
    private static readonly string NewPassword = $"Bb2!{Guid.NewGuid():N}";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [GeneratedRegex(@"https://app\.test/(?<page>[a-z-]+)#id=(?<id>[^&\s]+)&token=(?<token>\S+)")]
    private static partial Regex LinkPattern();

    private static string NewName() => $"mail-{Guid.NewGuid():N}"[..20];

    private static (string Page, string Id, string Token) LinkIn(EmailMessage email)
    {
        var link = LinkPattern().Match(email.Body);
        Assert.True(link.Success, email.Body);
        return (link.Groups["page"].Value, Uri.UnescapeDataString(link.Groups["id"].Value), link.Groups["token"].Value);
    }

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient http, string name, string email, string? password = null) =>
        http.PostAsync("/api/account/register", new MultipartFormDataContent
        {
            { new StringContent(email), "email" },
            { new StringContent(password ?? ApiFixture.Password), "password" },
            { new StringContent(name), "username" },
        }, Ct);

    private static Task<HttpResponseMessage> LoginAsync(HttpClient http, string identifier, string password) =>
        http.PostAsJsonAsync("/api/account/login", new LoginDto(identifier, password), Ct);

    private static Task<HttpResponseMessage> ConfirmAsync(HttpClient http, string id, string token, string? password = null) =>
        http.PostAsJsonAsync("/api/account/confirm-email", new ConfirmEmailDto(id, token, password ?? ApiFixture.Password), Ct);

    private static Task<HttpResponseMessage> ResetAsync(HttpClient http, string id, string token, string password) =>
        http.PostAsJsonAsync("/api/account/reset-password", new ResetPasswordDto(id, token, password), Ct);

    private static Task<HttpResponseMessage> AskAsync(HttpClient http, string what, string identifier) =>
        http.PostAsJsonAsync($"/api/account/{what}", new AccountEmailRequestDto(identifier), Ct);

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Response<string>>(Ct))!.Error;

    [Fact]
    public async Task An_account_works_only_after_its_email_is_confirmed()
    {
        var http = api.CreateApiClient();
        var name = NewName();
        var email = $"{name}@example.test";
        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(http, name, email)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await LoginAsync(http, name, ApiFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(http, name, "wrong")).StatusCode); // says nothing more

        var (page, id, token) = LinkIn(Assert.Single(await api.EmailsToAsync(email)));
        Assert.Equal("confirm-email", page);

        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(http, id, "nonsense")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(http, (await api.CreateUserAsync()).Id, token)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await ConfirmAsync(http, id, token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/account/me", Ct)).StatusCode); // and signed in
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(api.CreateApiClient(), name, ApiFixture.Password)).StatusCode);
    }

    [Fact]
    public async Task The_link_is_useless_without_the_password_the_account_was_made_with()
    {
        // Someone signs up with another person's address, hoping they click.
        var http = api.CreateApiClient();
        var name = NewName();
        var email = $"{name}@example.test";
        await RegisterAsync(http, name, email, NewPassword);
        var (_, id, token) = LinkIn(Assert.Single(await api.EmailsToAsync(email)));

        Assert.Equal(HttpStatusCode.Unauthorized, (await ConfirmAsync(http, id, token, ApiFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await LoginAsync(http, name, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Registering_a_used_address_looks_the_same_but_emails_its_owner()
    {
        var http = api.CreateApiClient();
        var owner = await api.CreateUserAsync();
        var name = NewName();

        var used = await RegisterAsync(http, name, owner.Email.ToUpperInvariant());
        var free = await RegisterAsync(http, NewName(), $"{NewName()}@example.test");

        Assert.Equal(free.StatusCode, used.StatusCode);
        Assert.Equal(await free.Content.ReadAsStringAsync(Ct), await used.Content.ReadAsStringAsync(Ct));
        Assert.Equal("You already have a Biscuit account", Assert.Single(await api.EmailsToAsync(owner.Email)).Subject);
        Assert.False(await api.WithDbAsync(db => db.Users.AnyAsync(u => u.UserName == name, Ct)));

        var weak = await RegisterAsync(http, NewName(), owner.Email, "weak");
        Assert.Equal(await ErrorOf(await RegisterAsync(http, NewName(), $"{NewName()}@example.test", "weak")), await ErrorOf(weak));
    }

    [Fact]
    public async Task Unconfirmed_accounts_reserve_neither_name_nor_address()
    {
        var http = api.CreateApiClient();
        var (squatted, other) = (NewName(), NewName());
        var email = $"{squatted}@example.test";
        await RegisterAsync(http, squatted, email, NewPassword);
        await RegisterAsync(http, other, $"{other}@example.test", NewPassword);
        var (_, oldId, oldToken) = LinkIn((await api.EmailsToAsync(email))[0]);

        // Clashes with both at once: the name of one, the address of the other.
        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(http, other, email)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(http, oldId, oldToken, NewPassword)).StatusCode);
        var (_, id, token) = LinkIn((await api.EmailsToAsync(email))[1]);
        Assert.Equal(HttpStatusCode.OK, (await ConfirmAsync(http, id, token)).StatusCode);
        Assert.Equal(1, await api.WithDbAsync(db => db.Users.CountAsync(u => u.UserName == other || u.Email == email, Ct)));
    }

    [Fact]
    public async Task Signing_up_twice_at_the_same_moment_makes_one_account()
    {
        var email = $"{NewName()}@example.test";
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => RegisterAsync(api.CreateApiClient(), NewName(), email)));

        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.BadRequest }));
        Assert.Equal(1, await api.WithDbAsync(db => db.Users.CountAsync(u => u.Email == email, Ct)));
    }

    [Fact]
    public async Task Other_people_cannot_see_or_message_unconfirmed_accounts()
    {
        var name = NewName();
        await RegisterAsync(api.CreateApiClient(), name, $"{name}@example.test");
        var id = await api.WithDbAsync(db => db.Users.Where(u => u.UserName == name).Select(u => u.Id).SingleAsync(Ct));
        await using var alice = await api.ConnectAsync(await api.CreateUserAsync());

        Assert.DoesNotContain(await alice.InvokeAsync<List<OnlineUserDto>>("GetUsers"), u => u.Id == id);
        await alice.AssertRejectedAsync("Recipient not found.", "SendMessage", new MessageRequestDto(id, "hi", Guid.NewGuid()));
    }

    [Fact]
    public async Task Asking_for_an_email_never_reveals_whether_the_account_exists()
    {
        var http = api.CreateApiClient();
        var user = await api.CreateUserAsync();
        foreach (var what in new[] { "forgot-password", "resend-confirmation" })
        {
            var known = await AskAsync(http, what, user.Email);
            var unknown = await AskAsync(http, what, $"{NewName()}@example.test");
            Assert.Equal(HttpStatusCode.OK, known.StatusCode);
            Assert.Equal(await known.Content.ReadAsStringAsync(Ct), await unknown.Content.ReadAsStringAsync(Ct));
        }

        // Already confirmed, so only the reset was sent.
        Assert.Equal("Reset your Biscuit password", Assert.Single(await api.EmailsToAsync(user.Email)).Subject);
    }

    [Fact]
    public async Task A_reset_works_once_signs_out_every_device_and_lifts_the_lockout()
    {
        var http = api.CreateApiClient();
        var user = await api.CreateUserAsync();
        await using var hub = await api.ConnectAsync(user);
        for (var i = 0; i < 5; i++) await LoginAsync(http, user.UserName, "wrong");

        var browser = api.CreateApiClient();
        await AskAsync(browser, "forgot-password", user.UserName);
        await AskAsync(browser, "forgot-password", user.UserName);
        var links = (await api.EmailsToAsync(user.Email)).Select(LinkIn).ToList();
        Assert.All(links, l => Assert.Equal("reset-password", l.Page));
        var (_, id, token) = links[0];

        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(browser, id, token, "weak")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ResetAsync(browser, id, token, NewPassword)).StatusCode);

        await hub.ClosedAsync();
        Assert.False(await api.WithDbAsync(db => db.Sessions.AnyAsync(s => s.UserId == user.Id, Ct)));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(browser, user.UserName, NewPassword)).StatusCode);

        var another = api.CreateApiClient();
        foreach (var link in links) // used, and cancelled by using the other one
            Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(another, link.Id, link.Token, ApiFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(another, user.UserName, ApiFixture.Password)).StatusCode);
        Assert.Equal("Your Biscuit password was changed", (await api.EmailsToAsync(user.Email))[^1].Subject);
    }

    [Fact]
    public async Task A_reset_also_confirms_the_address_and_the_two_links_are_not_interchangeable()
    {
        var http = api.CreateApiClient();
        var name = NewName();
        var email = $"{name}@example.test";
        await RegisterAsync(http, name, email);
        await AskAsync(http, "forgot-password", email);
        var links = (await api.EmailsToAsync(email)).Select(LinkIn).ToList();
        var (confirm, reset) = (links[0], links[1]);

        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(http, confirm.Id, confirm.Token, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(http, reset.Id, reset.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ResetAsync(http, reset.Id, reset.Token, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(http, email, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task One_address_gets_a_limited_number_of_emails()
    {
        var user = await api.CreateUserAsync();
        for (var i = 0; i < EmailAddressLimiter.PerWindow + 2; i++)
            Assert.Equal(HttpStatusCode.OK, (await AskAsync(api.CreateApiClient(), "forgot-password", user.Email)).StatusCode);

        Assert.Equal(EmailAddressLimiter.PerWindow, (await api.EmailsToAsync(user.Email)).Count);
    }
}
