using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using API.Data;
using API.DTOs;
using API.Hubs;
using API.Models;
using API.Services.Email;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Testcontainers.PostgreSql;

namespace API.Tests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}

/// <summary>
/// The real API against a throwaway PostgreSQL container, shared by all integration tests. Tests don't reset
/// the database: each one creates its own users, and everything in the app is scoped to users.
/// </summary>
public sealed class ApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Random per run, so no credential-like values live in the repository.
    public static readonly string Password = $"Aa1!{Guid.NewGuid():N}"; // meets the password policy
    public static readonly string TurnSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public const string Origin = "https://app.test";

    /// <summary>Sets the client IP the API sees, so tests don't share one auth rate-limit bucket.</summary>
    private const string ClientIpHeader = "X-Test-Client-Ip";
    private static int _lastIp;

    // Same image as docker-compose.yml.
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly string _uploads = Directory.CreateTempSubdirectory("api-tests-uploads-").FullName;

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        await WithDbAsync(db => db.Database.MigrateAsync());
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // UseSetting reaches Program.cs as command-line configuration, which beats environment variables and
        // any local .env. The tests therefore can't end up on the development database.
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(l => l.ClearProviders()); // rejected calls are expected here; keep the output readable
        builder.UseSetting("ConnectionStrings:DefaultConnection", _postgres.GetConnectionString());
        builder.UseSetting("Frontend:Origin", Origin);
        builder.UseSetting("Storage:LocalPath", _uploads);
        builder.UseSetting("WebRtc:TurnUrls", "turn:turn.test:3478");
        builder.UseSetting("WebRtc:TurnSecret", TurnSecret);
        builder.UseSetting("Email:Host", "smtp.test");
        builder.UseSetting("Email:From", "Biscuit <no-reply@app.test>");
        builder.ConfigureServices(s => s.AddSingleton<IStartupFilter, ClientIpStartupFilter>());
        builder.ConfigureTestServices(s => s.Replace(ServiceDescriptor.Singleton<IEmailSender>(Emails)));
    }

    /// <summary>Every email the API sent.</summary>
    public EmailInbox Emails { get; } = new();

    /// <summary>All emails sent to an address so far, including ones still queued when this is called.</summary>
    public async Task<IReadOnlyList<EmailMessage>> EmailsToAsync(string address)
    {
        // The queue sends in order, so once this one arrives everything before it has too.
        var marker = new EmailMessage($"{Guid.NewGuid():N}@marker.test", "marker", string.Empty);
        Services.GetRequiredService<EmailQueue>().Enqueue(marker);
        await Emails.WaitForAsync(marker, TestContext.Current.CancellationToken);
        return Emails.To(address);
    }

    /// <summary>Like one browser on our site: its own client IP, our Origin, and (by default) a cookie jar.</summary>
    public HttpClient CreateApiClient(bool handleCookies = true)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = handleCookies });
        client.DefaultRequestHeaders.Add("Origin", Origin);
        var n = Interlocked.Increment(ref _lastIp);
        client.DefaultRequestHeaders.Add(ClientIpHeader, $"10.0.{n / 250}.{n % 250 + 1}");
        return client;
    }

    /// <summary>Logs in through the API and returns the session cookie ("name=value").</summary>
    public async Task<string> LoginAsync(string userName)
    {
        var response = await CreateApiClient(handleCookies: false)
            .PostAsJsonAsync("/api/account/login", new LoginDto(userName, Password), TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';')[0];
    }

    /// <summary>Creates a user with a confirmed email and logs them in.</summary>
    public async Task<TestUser> CreateUserAsync(string prefix = "user")
    {
        using var scope = Services.CreateScope();
        var name = $"{prefix}-{Guid.NewGuid():N}"[..24];
        var user = new AppUser { UserName = name, Email = $"{name}@example.test", EmailConfirmed = true };

        var result = await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join(" ", result.Errors.Select(e => e.Description)));

        return new TestUser(user.Id, name, user.Email, await LoginAsync(name));
    }

    public Task<HubClient> ConnectAsync(TestUser user) => HubClient.ConnectAsync(this, user.Cookie);

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public Task WithDbAsync(Func<AppDbContext, Task> action) =>
        WithDbAsync(async db => { await action(db); return true; });

    public IHubContext<ChatHub> Hub => Services.GetRequiredService<IHubContext<ChatHub>>();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        Directory.Delete(_uploads, recursive: true);
    }

    private sealed class ClientIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[ClientIpHeader], out var ip))
                {
                    context.Connection.RemoteIpAddress = ip;
                }
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}

public sealed record TestUser(string Id, string UserName, string Email, string Cookie);
