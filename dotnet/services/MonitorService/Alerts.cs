using System.Net;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace MonitorService;

public interface IAlertSender
{
    Task SendAsync(IReadOnlyList<ServiceEvent> changes, CancellationToken ct);
}

/// <summary>Straight to the mail server, not through the notifications service: that may be the one that is down.</summary>
public class EmailAlerts(IConfiguration config, IOptions<MonitorOptions> options, ILogger<EmailAlerts> log) : IAlertSender
{
    public async Task SendAsync(IReadOnlyList<ServiceEvent> changes, CancellationToken ct)
    {
        if (config["Email:Host"] is not { Length: > 0 } host || options.Value.AlertEmails.Length == 0)
        {
            log.LogWarning("No alert sent: set Email:Host and Monitor:AlertEmails");
            return;
        }
        using var message = Compose(changes, config["Email:From"] ?? throw new InvalidOperationException("Missing setting Email:From."), options.Value.AlertEmails, config["Monitor:StatusPage"]);
        using var smtp = new SmtpClient { Timeout = 15_000 };
        await smtp.ConnectAsync(host, config.GetValue("Email:Port", 587), config.GetValue("Email:UseTls", true) ? SecureSocketOptions.StartTls : SecureSocketOptions.None, ct);
        if (config["Email:User"] is { Length: > 0 } user) await smtp.AuthenticateAsync(user, config["Email:Password"] ?? "", ct);
        await smtp.SendAsync(new SmtpSendRequest(message), ct);
        await smtp.DisconnectAsync(true, ct);
    }

    public static MimeMessage Compose(IReadOnlyList<ServiceEvent> changes, string from, string[] to, string? page)
    {
        static string En(ServiceStatus s) => s switch { ServiceStatus.Up => "is working again", ServiceStatus.Degraded => "has a problem", _ => "is DOWN" };
        static string Ar(ServiceStatus s) => s switch { ServiceStatus.Up => "عادت للعمل", ServiceStatus.Degraded => "بها مشكلة", _ => "متوقفة" };
        var first = changes[0];
        var message = new MimeMessage
        {
            Subject = changes.Count == 1 ? $"{first.Service} {En(first.Status)} | {first.Service} {Ar(first.Status)}" : $"{changes.Count} service changes | تغيرات في {changes.Count} خدمات",
        };
        message.From.Add(MailboxAddress.Parse(from));
        message.To.AddRange(to.Select(MailboxAddress.Parse));
        string Text(Func<ServiceStatus, string> say) => string.Join('\n', changes.Select(c => $"{c.Service} {say(c.Status)}{(c.Detail is null ? "" : $" ({c.Detail})")}, {c.At:yyyy-MM-dd HH:mm} UTC"));
        string Html(Func<ServiceStatus, string> say) => $"<p>{WebUtility.HtmlEncode(Text(say)).Replace("\n", "<br>")}</p>";
        var link = page is null ? "" : $"<p><a href=\"{WebUtility.HtmlEncode(page)}\">{WebUtility.HtmlEncode(page)}</a></p>";
        message.Body = new BodyBuilder
        {
            TextBody = $"{Text(En)}\n\n{Text(Ar)}\n\n{page}",
            HtmlBody = $"<div style=\"font-family:Segoe UI,Tahoma,Arial,sans-serif\"><div dir=\"ltr\">{Html(En)}</div><hr><div dir=\"rtl\" lang=\"ar\">{Html(Ar)}</div>{link}</div>",
        }.ToMessageBody();
        return message;
    }
}
