using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using API.Common;
using API.Data;
using API.DTOs;
using API.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace API.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class AccountTests(ApiFixture api)
{
    private static readonly byte[] Png = [.. Convert.FromHexString("89504E470D0A1A0A0000000D"), 1, 2, 3];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewName() => $"reg-{Guid.NewGuid():N}"[..20];

    private static MultipartFormDataContent RegisterForm(string username, string? email = null, string? password = null, byte[]? image = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(email ?? $"{username}@example.test"), "email" },
            { new StringContent(password ?? ApiFixture.Password), "password" },
            { new StringContent(username), "username" },
        };
        if (image is not null)
        {
            // A lying file name and content type: the server must not trust either.
            var file = new ByteArrayContent(image);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "profileImage", "../../evil.html");
        }
        return form;
    }

    private static async Task<Response<T>> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Response<T>>(Ct))!;

    private static Task<HttpResponseMessage> LoginAsync(HttpClient http, string identifier, string password) =>
        http.PostAsJsonAsync("/api/account/login", new LoginDto(identifier, password), Ct);

    [Fact]
    public async Task Register_login_and_read_own_profile()
    {
        var http = api.CreateApiClient();
        var name = NewName();

        var registered = await http.PostAsync("/api/account/register", RegisterForm(name, image: Png), Ct);
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        Assert.Equal(name, (await ReadAsync<UserDto>(registered)).Data!.UserName);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/account/me", Ct)).StatusCode); // signed in already

        foreach (var identifier in new[] { name, $"{name}@example.test" })
        {
            var login = await LoginAsync(http, identifier, ApiFixture.Password);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);

            var me = await http.GetAsync("/api/account/me", Ct);
            Assert.DoesNotContain("passwordHash", await me.Content.ReadAsStringAsync(Ct), StringComparison.OrdinalIgnoreCase);
            var user = (await ReadAsync<UserDto>(me)).Data!;
            Assert.Equal(name, user.UserName);
            Assert.Matches("^/uploads/[0-9a-f]{32}\\.png$", user.ProfileImage);

            var image = await http.GetAsync(user.ProfileImage, Ct);
            Assert.Equal(Png, await image.Content.ReadAsByteArrayAsync(Ct));
            Assert.Equal("nosniff", Assert.Single(image.Headers.GetValues("X-Content-Type-Options")));
        }
    }

    [Fact]
    public async Task Register_rejects_taken_names_and_emails()
    {
        var http = api.CreateApiClient();
        var existing = await api.CreateUserAsync();

        var sameName = await http.PostAsync("/api/account/register", RegisterForm(existing.UserName.ToUpperInvariant(), "other@example.test"), Ct);
        var sameEmail = await http.PostAsync("/api/account/register", RegisterForm(NewName(), existing.Email.ToUpperInvariant()), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, sameName.StatusCode);
        Assert.Equal("Username is already taken.", (await ReadAsync<string>(sameName)).Error);
        Assert.Equal(HttpStatusCode.BadRequest, sameEmail.StatusCode);
        Assert.Equal("User with this email already exists.", (await ReadAsync<string>(sameEmail)).Error);
    }

    [Fact]
    public async Task Register_rejects_bad_input()
    {
        var http = api.CreateApiClient();
        MultipartFormDataContent[] forms =
        [
            RegisterForm("a b"),
            RegisterForm("ab"),
            RegisterForm(NewName(), email: "not-an-email"),
            RegisterForm(NewName(), password: "weak"),
            RegisterForm(NewName(), image: Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>")),
        ];
        foreach (var form in forms)
        {
            var response = await http.PostAsync("/api/account/register", form, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.False((await ReadAsync<string>(response)).IsSuccess);
        }
    }

    [Fact]
    public async Task With_an_invite_code_configured_only_its_holders_can_register()
    {
        var code = Guid.NewGuid().ToString("N");
        await using var invited = api.WithWebHostBuilder(b => b.UseSetting("Registration:InviteCode", code));
        var http = invited.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        http.DefaultRequestHeaders.Add("Origin", ApiFixture.Origin);

        Assert.True((await ReadAsync<RegistrationInfoDto>(await http.GetAsync("/api/account/registration", Ct))).Data!.InviteRequired);
        Assert.False((await ReadAsync<RegistrationInfoDto>(await api.CreateApiClient().GetAsync("/api/account/registration", Ct))).Data!.InviteRequired);

        // A taken name must look the same as a free one to someone without a code.
        var existing = await api.CreateUserAsync();
        foreach (var (name, given) in new[] { (NewName(), null), (NewName(), code[..^1]), (existing.UserName, "wrong") })
        {
            var form = RegisterForm(name);
            if (given is not null) form.Add(new StringContent(given), "inviteCode");
            var refused = await http.PostAsync("/api/account/register", form, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("That invite code isn't valid.", (await ReadAsync<string>(refused)).Error);
        }

        var accepted = RegisterForm(NewName());
        accepted.Add(new StringContent($" {code} "), "inviteCode");
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/account/register", accepted, Ct)).StatusCode);
    }

    [Fact]
    public async Task Login_does_not_reveal_whether_an_account_exists()
    {
        var http = api.CreateApiClient();
        var user = await api.CreateUserAsync();

        var wrongPassword = await LoginAsync(http, user.UserName, "wrong");
        var unknownUser = await LoginAsync(http, NewName(), "wrong");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(wrongPassword.StatusCode, unknownUser.StatusCode);
        Assert.Equal(await wrongPassword.Content.ReadAsStringAsync(Ct), await unknownUser.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        var http = api.CreateApiClient();
        var user = await api.CreateUserAsync();
        for (var i = 0; i < 5; i++) await LoginAsync(http, user.UserName, "wrong");

        var correct = await LoginAsync(http, user.UserName, ApiFixture.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, correct.StatusCode);
        Assert.Equal("Too many failed attempts. Try again later.", (await ReadAsync<string>(correct)).Error);
    }

    [Fact]
    public async Task Auth_endpoints_are_rate_limited_per_client_ip()
    {
        var http = api.CreateApiClient();
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(http, NewName(), "x")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(http, NewName(), "x")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(api.CreateApiClient(), NewName(), "x")).StatusCode);
    }

    [Fact]
    public async Task Health_endpoints_report_ready()
    {
        var http = api.CreateApiClient();
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/ready", Ct)).StatusCode);
    }

    [Fact]
    public async Task Migrations_match_the_model() =>
        Assert.False(await api.WithDbAsync((AppDbContext db) => Task.FromResult(db.Database.HasPendingModelChanges())));
}
