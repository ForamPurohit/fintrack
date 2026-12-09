using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace FinTrack.Notifications;

public sealed record EmailMessage(string To, string Subject, string TextBody, string HtmlBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

/// <summary>SMTP via MailKit. Locally this points at MailHog, which catches every email in a web inbox.</summary>
public sealed class SmtpEmailSender(IConfiguration config, ILogger<SmtpEmailSender> log) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress("FinTrack", config["Smtp:From"] ?? "no-reply@fintrack.local"));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();

        using var smtp = new SmtpClient();
        var useTls = config.GetValue("Smtp:UseStartTls", false);
        await smtp.ConnectAsync(config["Smtp:Host"] ?? "localhost", config.GetValue("Smtp:Port", 1025),
            useTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None, ct);
        if (config["Smtp:Username"] is { Length: > 0 } user)
            await smtp.AuthenticateAsync(user, config["Smtp:Password"], ct);
        await smtp.SendAsync(mime, ct);
        await smtp.DisconnectAsync(quit: true, ct);
        log.LogInformation("Sent '{Subject}' to {To}", message.Subject, message.To);
    }
}
