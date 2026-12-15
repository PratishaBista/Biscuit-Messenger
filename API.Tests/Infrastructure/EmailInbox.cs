using System.Collections.Concurrent;
using API.Services.Email;

namespace API.Tests.Infrastructure;

/// <summary>Stands in for the SMTP server and keeps what it was given.</summary>
public sealed class EmailInbox : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> To(string address) =>
        [.. _sent.Where(m => string.Equals(m.To, address, StringComparison.OrdinalIgnoreCase))];

    public async Task WaitForAsync(EmailMessage message, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!_sent.Contains(message)) await Task.Delay(10, timeout.Token);
    }
}
