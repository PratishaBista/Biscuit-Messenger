using System.Threading.Channels;

namespace API.Services.Email;

/// <summary>
/// Sends emails in the background, so a request takes equally long whether or not it led to an email (which would
/// reveal if an account exists), and a slow mail server never blocks anyone. In memory: a message still waiting
/// when the process stops is lost, and the user asks for another.
/// </summary>
public sealed class EmailQueue(IEmailSender sender, ILogger<EmailQueue> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10)];

    private readonly Channel<EmailMessage> _waiting = Channel.CreateBounded<EmailMessage>(1_000);

    public void Enqueue(EmailMessage message)
    {
        if (!_waiting.Writer.TryWrite(message)) logger.LogError("Email queue is full; \"{Subject}\" was dropped", message.Subject);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in _waiting.Reader.ReadAllAsync(stoppingToken))
        {
            await DeliverAsync(message, stoppingToken);
        }
    }

    private async Task DeliverAsync(EmailMessage message, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await sender.SendAsync(message, ct);
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Never log the recipient or the body: the body contains the link.
                if (attempt == RetryDelays.Length)
                {
                    logger.LogError(ex, "Couldn't send \"{Subject}\"", message.Subject);
                    return;
                }
                logger.LogWarning("Sending \"{Subject}\" failed ({Error}); trying again", message.Subject, ex.Message);
                await Task.Delay(RetryDelays[attempt], ct);
            }
        }
    }
}
