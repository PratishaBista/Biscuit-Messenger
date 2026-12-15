using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using API.Configuration;
using API.Services.Calls;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace API.Tests.Unit;

public sealed class IceServerProviderTests
{
    private const string Secret = "unit-test-turn-secret-0123456789abcdef";
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));

    private IceServerProvider Create(WebRtcOptions options) => new(Options.Create(options), _clock);

    [Fact]
    public void Without_turn_only_stun_is_returned()
    {
        var server = Assert.Single(Create(new WebRtcOptions { StunUrls = "stun:a, stun:b" }).GetFor("ann"));
        Assert.Equal(["stun:a", "stun:b"], server.Urls);
        Assert.Null(server.Credential);
    }

    [Fact]
    public void Turn_credentials_follow_the_coturn_rest_scheme()
    {
        var servers = Create(new WebRtcOptions { TurnUrls = "turn:t", TurnSecret = Secret, TurnCredentialLifetimeMinutes = 60 }).GetFor("ann");

        var turn = servers[1];
        Assert.Equal("1800003600:ann", turn.Username); // now + 60 min
        Assert.Equal(
            Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes("1800003600:ann"))),
            turn.Credential);
        Assert.DoesNotContain(Secret, JsonSerializer.Serialize(servers));
    }

    [Theory]
    [InlineData("", "", true)] // TURN is optional
    [InlineData("turn:t", "", false)]
    [InlineData("turn:t", "too-short", false)]
    [InlineData("turn:t", "change-me-generate-a-long-random-secret", false)]
    [InlineData("turn:t", Secret, true)]
    public void Turn_needs_a_real_secret(string urls, string secret, bool valid) =>
        Assert.Equal(valid, WebRtcOptions.HasUsableTurnSecret(new WebRtcOptions { TurnUrls = urls, TurnSecret = secret }));

    [Theory]
    [InlineData("", false)]
    [InlineData("too-short", false)]
    [InlineData("change-me-0123456789-0123456789-0123456789", false)]
    [InlineData("a-perfectly-fine-signing-key-0123456789", true)]
    public void Jwt_needs_a_real_key(string key, bool valid) =>
        Assert.Equal(valid, JwtOptions.HasUsableKey(new JwtOptions { SecretKey = key }));
}
