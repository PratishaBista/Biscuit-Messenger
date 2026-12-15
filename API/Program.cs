using System.Threading.RateLimiting;
using API.Common;
using API.Configuration;
using API.Data;
using API.Endpoints;
using API.Extensions;
using API.Hubs;
using API.Models;
using API.Security;
using API.Services.Blocks;
using API.Services.Calls;
using API.Services.Email;
using API.Services.Presence;
using API.Services.Sessions;
using API.Services.Storage;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

// Local development convenience: pull variables from a git-ignored .env file (never overrides real env vars).
DotEnv.Load();

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ---------- Configuration (fail fast on startup if anything required is missing) ----------
var sessionOptions = config.GetSection(LoginSessionOptions.SectionName).Get<LoginSessionOptions>() ?? new LoginSessionOptions();
builder.Services.AddOptions<LoginSessionOptions>()
    .Bind(config.GetSection(LoginSessionOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<FrontendOptions>()
    .Bind(config.GetSection(FrontendOptions.SectionName))
    .Validate(o => o.GetOrigins().Length > 0, "Frontend:Origin must be set (env Frontend__Origin).")
    .ValidateOnStart();

builder.Services.AddOptions<RegistrationOptions>()
    .Bind(config.GetSection(RegistrationOptions.SectionName))
    .Validate(RegistrationOptions.HasUsableInviteCode, $"Registration:InviteCode (env Registration__InviteCode) must be at least {RegistrationOptions.MinInviteCodeLength} characters, or empty for open registration.")
    .ValidateOnStart();

builder.Services.AddOptions<EmailOptions>()
    .Bind(config.GetSection(EmailOptions.SectionName))
    .Validate(EmailOptions.IsComplete, "Email:Host and Email:From must be set (env Email__Host, Email__From).")
    .Validate(EmailOptions.ProtectsPassword, "Email:Security must be StartTls or SslOnConnect when Email:Password is set.")
    .ValidateOnStart();

builder.Services.AddOptions<StorageOptions>().Bind(config.GetSection(StorageOptions.SectionName));

builder.Services.AddOptions<WebRtcOptions>()
    .Bind(config.GetSection(WebRtcOptions.SectionName))
    .ValidateDataAnnotations()
    .Validate(WebRtcOptions.HasUsableTurnSecret, "WebRtc:TurnSecret must be set (env WebRtc__TurnSecret), at least 32 bytes, when WebRtc:TurnUrls is set.")
    .ValidateOnStart();

var connectionString = config.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("ConnectionStrings:DefaultConnection must be set (env ConnectionStrings__DefaultConnection).");
}

// ---------- Reverse proxy (real client IP and scheme) ----------
var proxyOptions = config.GetSection(ReverseProxyOptions.SectionName).Get<ReverseProxyOptions>() ?? new ReverseProxyOptions();
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1; // exactly one proxy hop (Caddy) in front of the API
    foreach (var network in proxyOptions.GetTrustedNetworks())
    {
        o.KnownIPNetworks.Add(network); // loopback proxies are trusted by default
    }
});

// ---------- Data & identity ----------
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));

builder.Services.AddIdentityCore<AppUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-";
        o.Lockout.AllowedForNewUsers = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.ProviderName;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders()
    .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName);

// ---------- Authentication (ADR-0007) ----------
// An encrypted HttpOnly cookie that refers to a session row. The row is checked on every request, so logout
// takes effect immediately.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("webrtc-signalr");
if (!string.IsNullOrWhiteSpace(sessionOptions.KeysPath))
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(sessionOptions.KeysPath));
}

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        // __Host- makes browsers insist on Secure, Path=/ and no Domain, so a sibling subdomain can't plant one.
        // The dev server is plain http://localhost, where browsers don't accept that prefix.
        var isDevelopment = builder.Environment.IsDevelopment();
        o.Cookie.Name = isDevelopment ? "session" : "__Host-session";
        o.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.None : CookieSecurePolicy.Always;
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.Path = "/";
        o.ExpireTimeSpan = TimeSpan.FromDays(sessionOptions.LifetimeDays);
        o.SlidingExpiration = false;

        // This is an API: answer with status codes, not redirects to a login page.
        o.Events.OnRedirectToLogin = context => { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        o.Events.OnValidatePrincipal = async context =>
        {
            var sessions = context.HttpContext.RequestServices.GetRequiredService<SessionService>();
            if (context.Principal?.FindSessionId() is not { } id || !await sessions.IsActiveAsync(id))
            {
                context.RejectPrincipal();
            }
        };
    });

builder.Services.AddAuthorization();

// ---------- Rate limiting (per client IP on auth endpoints) ----------
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AccountEndpoint.AuthRateLimitPolicy, http =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.OnRejected = async (ctx, ct) =>
        await ctx.HttpContext.Response.WriteAsJsonAsync(Response<string>.Failure("Too many requests. Try again shortly."), ct);
});

// ---------- Health ----------
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database", tags: ["ready"]);

// ---------- Application services ----------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<BlockService>();
builder.Services.AddScoped<PresenceAnnouncer>();
builder.Services.AddScoped<AccountEmails>();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddSingleton<EmailAddressLimiter>();
builder.Services.AddSingleton<EmailQueue>();
builder.Services.AddHostedService(services => services.GetRequiredService<EmailQueue>());
builder.Services.AddSingleton<SessionConnections>();
builder.Services.AddSingleton<IFileStorage, LocalFileStorage>();
builder.Services.AddSingleton<IPresenceTracker, PresenceTracker>();
builder.Services.AddSingleton<ICallTracker, CallTracker>();
builder.Services.AddSingleton<IceServerProvider>();
builder.Services.AddSingleton<HubRateLimitFilter>();

builder.Services.AddSignalR(o => o.AddFilter<HubRateLimitFilter>());
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

var app = builder.Build();

// ---------- Pipeline ----------
app.UseForwardedHeaders(); // must run first so everything below sees the real client IP/scheme
app.UseExceptionHandler(); // ProblemDetails, no stack traces to clients

// Security headers. The API serves JSON and images only, so it never needs to be framed or run scripts.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
    await next();
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseHsts();
}

app.UseHttpsRedirection();

var storage = app.Services.GetRequiredService<IOptions<StorageOptions>>().Value;
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(((LocalFileStorage)app.Services.GetRequiredService<IFileStorage>()).RootPath),
    RequestPath = storage.RequestPath,
});

app.UseMiddleware<OriginCheckMiddleware>();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHub<ChatHub>("/hubs/chat", o => o.CloseOnAuthenticationExpiration = true);
app.MapAccountEndpoint();
app.MapAccountEmailEndpoint();
app.MapSettingsEndpoint();

// Liveness: the process is up. Readiness: dependencies (PostgreSQL) are reachable.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
app.MapGet("/", () => "API is running!").AllowAnonymous();

app.Run();

public partial class Program; // for WebApplicationFactory in integration tests
