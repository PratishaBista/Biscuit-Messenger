using API.Configuration;
using MailKit;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;

namespace API.Services.Email;

public sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        using var mail = new MimeMessage();
        mail.From.Add(MailboxAddress.Parse(o.From));
        mail.To.Add(new MailboxAddress(string.Empty, message.To));
        mail.Subject = message.Subject;
        mail.Body = new TextPart("plain") { Text = message.Body };

        using var smtp = new SmtpClient { Timeout = 15_000 };
        await smtp.ConnectAsync(o.Host, o.Port, o.Security, ct);
        if (o.UserName.Length > 0) await smtp.AuthenticateAsync(o.UserName, o.Password, ct);
        await smtp.SendAsync(new SendRequest(mail), ct);
        await smtp.DisconnectAsync(quit: true, ct);
    }
}
