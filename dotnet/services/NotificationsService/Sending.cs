using System.Net;
using System.Text.RegularExpressions;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using MimeKit;

namespace NotificationsService;

public static class Links
{
    public static bool IsSafe(string link) =>
        (link.StartsWith('/') && !link.StartsWith("//") && !link.StartsWith("/\\")) ||
        (Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme is "http" or "https");
}

/// <summary>Templates in the database win; anything not there falls back to the Templates section of appsettings.</summary>
public partial class Templates(NotificationsDb db, IConfiguration config)
{
    public async Task<NotificationTemplate?> FindAsync(string key, CancellationToken ct) =>
        await db.Templates.AsNoTracking().SingleOrDefaultAsync(t => t.TemplateKey == key, ct)
        ?? config.GetSection("Templates").Get<NotificationTemplate[]>()?.FirstOrDefault(t => t.TemplateKey == key);

    public static string Fill(string template, Dictionary<string, string> data, int max = int.MaxValue)
    {
        var s = Placeholder().Replace(template, m => data.GetValueOrDefault(m.Groups[1].Value, ""));
        return s.Length > max ? s[..max] : s;
    }

    [GeneratedRegex(@"\{\{(\w+)\}\}")] private static partial Regex Placeholder();
}

public static class EmailSettings
{
    public static bool Enabled(IConfiguration c) => !string.IsNullOrEmpty(c["Email:Host"]);
}

/// <summary>Sends queued e-mail over your SMTP relay, retrying with growing delays. Safe with several replicas.</summary>
public class EmailWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<EmailWorker> log) : BackgroundService
{
    private const int MaxAttempts = 8;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await SendBatchAsync(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogError(e, "E-mail pass failed"); }
            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task SendBatchAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDb>();
        var now = DateTime.UtcNow;
        var batch = await db.Notifications.AsNoTracking()
            .Where(n => n.EmailState == EmailState.Pending && n.NextAttemptAt <= now)
            .OrderBy(n => n.NextAttemptAt).Take(20).ToListAsync(ct);

        foreach (var n in batch)
        {
            var lease = DateTime.UtcNow.AddMinutes(3);
            var row = db.Notifications.Where(x => x.Id == n.Id);
            if (await row.Where(x => x.Attempts == n.Attempts && x.NextAttemptAt <= now)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Attempts, n.Attempts + 1).SetProperty(x => x.NextAttemptAt, lease), ct) == 0) continue;
            try
            {
                await SendAsync(n, ct);
                await row.ExecuteUpdateAsync(s => s.SetProperty(x => x.EmailState, EmailState.Sent), ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                var state = n.Attempts + 1 >= MaxAttempts ? EmailState.Failed : EmailState.Pending;
                var next = DateTime.UtcNow.AddSeconds(30 * Math.Pow(2, n.Attempts));
                await row.ExecuteUpdateAsync(s => s.SetProperty(x => x.EmailState, state).SetProperty(x => x.NextAttemptAt, next), ct);
                log.LogWarning(e, "E-mail for notification {Id} failed (attempt {Attempt})", n.Id, n.Attempts + 1);
            }
        }
    }

    private async Task SendAsync(Notification n, CancellationToken ct)
    {
        using var message = Compose(n, config["Email:From"] ?? throw new InvalidOperationException("Missing setting Email:From."), config["Email:PortalBaseUrl"]);
        using var smtp = new SmtpClient();
        await smtp.ConnectAsync(config["Email:Host"]!, config.GetValue("Email:Port", 587),
            config.GetValue("Email:UseTls", true) ? SecureSocketOptions.StartTls : SecureSocketOptions.None, ct);
        if (config["Email:User"] is { Length: > 0 } user) await smtp.AuthenticateAsync(user, config["Email:Password"] ?? "", ct);
        await smtp.SendAsync(new SmtpSendRequest(message), ct);
        await smtp.DisconnectAsync(true, ct);
    }

    /// <summary>One message with both languages, Arabic laid out right-to-left. All data is HTML-encoded.</summary>
    public static MimeMessage Compose(Notification n, string from, string? baseUrl)
    {
        static string H(string s) => WebUtility.HtmlEncode(s).Replace("\n", "<br>");
        var url = n.Link?.StartsWith('/') == true ? baseUrl?.TrimEnd('/') + n.Link : n.Link;
        string Button(string label) => url is null || !url.StartsWith("http") ? "" :
            $"<p><a href=\"{H(url)}\">{label}</a></p>";
        var message = new MimeMessage { Subject = $"{n.TitleEn} | {n.TitleAr}".ReplaceLineEndings(" ") };
        message.From.Add(MailboxAddress.Parse(from));
        message.To.Add(MailboxAddress.Parse(n.Email!));
        message.Body = new BodyBuilder
        {
            TextBody = $"{n.TitleEn}\n{n.BodyEn}\n\n{n.TitleAr}\n{n.BodyAr}\n\n{url}",
            HtmlBody = $"""
                <div style="font-family:Segoe UI,Tahoma,Arial,sans-serif;max-width:600px">
                <div dir="ltr" lang="en"><h2>{H(n.TitleEn)}</h2><p>{H(n.BodyEn)}</p>{Button("Open")}</div><hr>
                <div dir="rtl" lang="ar"><h2>{H(n.TitleAr)}</h2><p>{H(n.BodyAr)}</p>{Button("فتح")}</div>
                </div>
                """,
        }.ToMessageBody();
        return message;
    }
}
