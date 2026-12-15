using System.Text.Json;
using API.DTOs;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace API.Tests.Infrastructure;

/// <summary>
/// One browser tab: a real SignalR client over WebSockets that records every event it receives.
/// </summary>
public sealed class HubClient : IAsyncDisposable
{
    private const string Barrier = "TestBarrier";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static readonly Dictionary<string, Type[]> Events = new()
    {
        ["UserOnline"] = [typeof(string)],
        ["UserOffline"] = [typeof(string)],
        ["ReceiveNewMessage"] = [typeof(MessageResponseDto)],
        ["MessagesRead"] = [typeof(string), typeof(string)],
        ["UsersChanged"] = [],
        ["BlockChanged"] = [typeof(string), typeof(bool)],
        ["UserTyping"] = [typeof(string)],
        ["IncomingCall"] = [typeof(IncomingCallDto)],
        ["CallAccepted"] = [typeof(Guid)],
        ["CallEnded"] = [typeof(Guid), typeof(string)],
        ["ReceiveOffer"] = [typeof(Guid), typeof(string)],
        ["ReceiveAnswer"] = [typeof(Guid), typeof(string)],
        ["ReceiveIceCandidate"] = [typeof(Guid), typeof(string)],
        [Barrier] = [typeof(Guid)],
    };

    private readonly ApiFixture _api;
    private readonly HubConnection _connection;
    private readonly Lock _lock = new();
    private readonly List<ReceivedEvent> _received = [];
    private TaskCompletionSource _changed = NewSignal();
    private readonly TaskCompletionSource _closed = NewSignal();

    private HubClient(ApiFixture api, HubConnection connection)
    {
        _api = api;
        _connection = connection;
        connection.Closed += _ => { _closed.TrySetResult(); return Task.CompletedTask; };
        foreach (var (name, types) in Events)
        {
            connection.On(name, types, args =>
            {
                Record(new ReceivedEvent(name, args!));
                return Task.CompletedTask;
            });
        }
    }

    public HubConnectionState State => _connection.State;

    /// <summary>Connects and returns once the server has finished OnConnectedAsync.</summary>
    public static async Task<HubClient> ConnectAsync(ApiFixture api, string? cookie)
    {
        var client = new HubClient(api, Build(api, cookie));
        await client._connection.StartAsync(TestContext.Current.CancellationToken);
        // StartAsync returns at the handshake. Invocations only run after OnConnectedAsync, so this waits for it.
        await client.InvokeAsync<RtcConfigDto>("GetRtcConfig");
        return client;
    }

    /// <summary>Waits until the server has closed this connection.</summary>
    public Task ClosedAsync() => _closed.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);

    public static HubConnection Build(WebApplicationFactory<Program> api, string? cookie, string? origin = ApiFixture.Origin) =>
        new HubConnectionBuilder()
            .WithUrl("https://localhost/hubs/chat", HttpTransportType.WebSockets, o =>
            {
                if (cookie is not null) o.Headers["Cookie"] = cookie;
                if (origin is not null) o.Headers["Origin"] = origin;
                o.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                o.WebSocketFactory = async (context, ct) =>
                {
                    var client = api.Server.CreateWebSocketClient();
                    client.ConfigureRequest = request =>
                    {
                        foreach (var (name, value) in o.Headers) request.Headers[name] = value;
                    };
                    return await client.ConnectAsync(context.Uri, ct);
                };
            })
            .Build();

    public Task InvokeAsync(string method, params object?[] args) =>
        _connection.InvokeCoreAsync(method, args, TestContext.Current.CancellationToken);

    public Task<T> InvokeAsync<T>(string method, params object?[] args) =>
        _connection.InvokeCoreAsync<T>(method, args, TestContext.Current.CancellationToken);

    /// <summary>Asserts that the hub rejects the call with a message meant for the user.</summary>
    public async Task AssertRejectedAsync(string expectedMessage, string method, params object?[] args)
    {
        var ex = await Assert.ThrowsAsync<HubException>(() => InvokeAsync(method, args));
        Assert.EndsWith($"HubException: {expectedMessage}", ex.Message);
    }

    public Task<MessageResponseDto> SendAsync(TestUser to, string content, Guid? clientMessageId = null) =>
        InvokeAsync<MessageResponseDto>("SendMessage", new MessageRequestDto(to.Id, content, clientMessageId ?? Guid.NewGuid()));

    /// <summary>Waits for an event with exactly these arguments.</summary>
    public Task ExpectAsync(string name, params object[] args) =>
        WaitForAsync(e => e.Name == name && e.Args.SequenceEqual(args), $"{name}({string.Join(", ", args)})");

    /// <summary>Waits for the first event with this name and returns its first argument.</summary>
    public async Task<T> ExpectAsync<T>(string name) =>
        (T)(await WaitForAsync(e => e.Name == name, name)).Args[0]!;

    /// <summary>
    /// Everything received so far with this name. SignalR delivers in order per connection, so a marker sent now
    /// arrives after everything the server already sent. That proves absence without sleeping.
    /// </summary>
    public async Task<IReadOnlyList<ReceivedEvent>> ReceivedAsync(string name)
    {
        var marker = Guid.NewGuid();
        await _api.Hub.Clients.Client(_connection.ConnectionId!).SendAsync(Barrier, marker, TestContext.Current.CancellationToken);
        await ExpectAsync(Barrier, marker);
        lock (_lock)
        {
            return _received.Where(e => e.Name == name).ToList();
        }
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    private async Task<ReceivedEvent> WaitForAsync(Func<ReceivedEvent, bool> match, string description)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(Timeout);
        while (true)
        {
            Task changed;
            lock (_lock)
            {
                if (_received.FirstOrDefault(match) is { } found) return found;
                changed = _changed.Task;
            }
            try
            {
                await changed.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                string got;
                lock (_lock) got = string.Join("; ", _received.Select(e => $"{e.Name}({JsonSerializer.Serialize(e.Args)})"));
                throw new TimeoutException($"Expected {description}. Received: [{got}]");
            }
        }
    }

    private void Record(ReceivedEvent e)
    {
        TaskCompletionSource signal;
        lock (_lock)
        {
            _received.Add(e);
            signal = _changed;
            _changed = NewSignal();
        }
        signal.SetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public sealed record ReceivedEvent(string Name, object?[] Args);
