using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using API.Common;
using API.Data;
using API.DTOs;
using API.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace API.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class AccountTests(ApiFixture api)
{
    private static readonly byte[] Png = [.. Convert.FromHexString("89504E470D0A1A0A0000000D"), 1, 2, 3];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewName() => $"reg-{Guid.NewGuid():N}"[..20];

    private static MultipartFormDataContent RegisterForm(string username, string? email = null, string password = ApiFixture.Password, byte[]? image = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent("Test Person"), "fullName" },
            { new StringContent(email ?? $"{username}@example.test"), "email" },
            { new StringContent(password), "password" },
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

    private static Task<HttpResponseMessage> GetMeAsync(HttpClient http, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/account/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http.SendAsync(request, Ct);
    }

    [Fact]
    public async Task Register_login_and_read_own_profile()
    {
        var http = api.CreateApiClient();
        var name = NewName();

        var registered = await http.PostAsync("/api/account/register", RegisterForm(name, image: Png), Ct);
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);

        foreach (var identifier in new[] { name, $"{name}@example.test" })
        {
            var login = await LoginAsync(http, identifier, ApiFixture.Password);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            var token = (await ReadAsync<string>(login)).Data!;

            var me = await GetMeAsync(http, token);
            Assert.DoesNotContain("passwordHash", await me.Content.ReadAsStringAsync(Ct), StringComparison.OrdinalIgnoreCase);
            var user = (await ReadAsync<UserDto>(me)).Data!;
            Assert.Equal(name, user.UserName);
            Assert.Matches("^https://localhost/uploads/[0-9a-f]{32}\\.png$", user.ProfileImage);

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
    public async Task Login_does_not_reveal_whether_an_account_exists()
    {
        var http = api.CreateApiClient();
        var user = await api.CreateUserAsync();

        var wrongPassword = await LoginAsync(http, user.UserName, "Wrong1!");
        var unknownUser = await LoginAsync(http, NewName(), "Wrong1!");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(wrongPassword.StatusCode, unknownUser.StatusCode);
        Assert.Equal(await wrongPassword.Content.ReadAsStringAsync(Ct), await unknownUser.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        var http = api.CreateApiClient();
        var user = await api.CreateUserAsync();
        for (var i = 0; i < 5; i++) await LoginAsync(http, user.UserName, "Wrong1!");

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

    [Theory]
    [InlineData("valid", HttpStatusCode.OK)]
    [InlineData("wrong-key", HttpStatusCode.Unauthorized)]
    [InlineData("expired", HttpStatusCode.Unauthorized)]
    [InlineData("wrong-issuer", HttpStatusCode.Unauthorized)]
    [InlineData("wrong-audience", HttpStatusCode.Unauthorized)]
    [InlineData("unsigned", HttpStatusCode.Unauthorized)]
    public async Task Only_tokens_issued_by_this_api_are_accepted(string variant, HttpStatusCode expected)
    {
        var user = await api.CreateUserAsync();
        var key = variant == "wrong-key" ? "another-signing-key-0123456789-0123456789" : ApiFixture.JwtKey;
        var now = DateTime.UtcNow;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Claims = new Dictionary<string, object> { ["sub"] = user.Id, ["unique_name"] = user.UserName },
            Issuer = variant == "wrong-issuer" ? "someone-else" : "webrtc-signalr-api",
            Audience = variant == "wrong-audience" ? "someone-else" : "webrtc-signalr-client",
            IssuedAt = now.AddHours(-2),
            NotBefore = now.AddHours(-2),
            Expires = variant == "expired" ? now.AddMinutes(-5) : now.AddHours(1),
            SigningCredentials = variant == "unsigned"
                ? null
                : new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256),
        });

        Assert.Equal(expected, (await GetMeAsync(api.CreateApiClient(), token)).StatusCode);
    }

    [Fact]
    public async Task The_query_string_token_only_works_for_hubs()
    {
        var user = await api.CreateUserAsync();
        var response = await api.CreateApiClient().GetAsync($"/api/account/me?access_token={user.Token}", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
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
