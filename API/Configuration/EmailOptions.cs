using MailKit.Security;
using MimeKit;

namespace API.Configuration;

/// <summary>
/// The SMTP server that sends account emails, bound from "Email" (env: Email__Host, Email__Port, Email__UserName,
/// Email__Password, Email__From, Email__Security). In development this is Mailpit, which delivers nothing and shows
/// every message at http://localhost:8026.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;

    /// <summary>e.g. "Biscuit &lt;no-reply@example.com&gt;".</summary>
    public string From { get; set; } = string.Empty;

    /// <summary>StartTls, SslOnConnect or None. With StartTls, sending fails if the server doesn't offer encryption.</summary>
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.StartTls;

    public static bool IsComplete(EmailOptions o) =>
        o.Host.Length > 0 && o.Port is > 0 and <= 65535 && MailboxAddress.TryParse(o.From, out _);

    /// <summary>Never send the SMTP password over a connection that may be unencrypted.</summary>
    public static bool ProtectsPassword(EmailOptions o) =>
        o.Password.Length == 0 || o.Security is SecureSocketOptions.StartTls or SecureSocketOptions.SslOnConnect;
}
