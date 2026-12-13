using System.Threading.RateLimiting;
using API.Common;
using API.Configuration;
using API.Data;
using API.Endpoints;
using API.Hubs;
using API.Models;
using API.Services;
using API.Services.Calls;
using API.Services.Presence;
using API.Services.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

// Local development convenience: pull variables from a git-ignored .env file (never overrides real env vars).
DotEnv.Load();

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ---------- Configuration (fail fast on startup if anything required is missing) ----------
builder.Services.AddOptions<JwtOptions>()
    .Bind(config.GetSection(JwtOptions.SectionName))
    .ValidateDataAnnotations()
    .Validate(JwtOptions.HasUsableKey, "Jwt:SecretKey must be set (env Jwt__SecretKey), at least 32 bytes, and not the placeholder value.")
    .ValidateOnStart();

builder.Services.AddOptions<FrontendOptions>()
    .Bind(config.GetSection(FrontendOptions.SectionName))
    .Validate(o => o.GetOrigins().Length > 0, "Frontend:Origin must be set (env Frontend__Origin).")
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
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

// ---------- Authentication ----------
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

// Configured from validated JwtOptions instead of reading raw configuration.
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>, IHostEnvironment>((options, jwtOptions, env) =>
    {
        var jwt = jwtOptions.Value;
        options.RequireHttpsMetadata = !env.IsDevelopment();
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(jwt.GetSigningKeyBytes()),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
        };

        // Browsers can't set headers on WebSocket requests, so SignalR sends the token in the query
        // string. Accept it there ONLY for hub endpoints. Proxies must not log query strings.
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            },
        };
    });

builder.Services.AddAuthorization();

// ---------- CORS ----------
var allowedOrigins = config.GetSection(FrontendOptions.SectionName).Get<FrontendOptions>()?.GetOrigins() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials())); // SignalR negotiation needs credentials mode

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
builder.Services.AddScoped<TokenService>();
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

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHub<ChatHub>("/hubs/chat");
app.MapAccountEndpoint();

// Liveness: the process is up. Readiness: dependencies (PostgreSQL) are reachable.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
app.MapGet("/", () => "API is running!").AllowAnonymous();

app.Run();

public partial class Program; // for WebApplicationFactory in integration tests
