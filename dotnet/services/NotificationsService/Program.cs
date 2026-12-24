using Microsoft.EntityFrameworkCore;
using NotificationsService;
using Platform.Clients;
using Platform.ServiceKit;

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformService<NotificationsDb>();
builder.Services.AddValidation();
builder.Services.AddScoped<Templates>();
if (EmailSettings.Enabled(builder.Configuration)) builder.Services.AddHostedService<EmailWorker>();
var app = builder.Build();
app.UsePlatformService();

var api = app.MapGroup("/api/notifications").WithTags("Notifications");

api.MapPost("/", async (SendNotification n, NotificationsDb db, Templates templates, CurrentUser caller, IConfiguration config, CancellationToken ct) =>
{
    if (n.UserId is null && n.Role is null && n.Email is null) throw AppException.Invalid("no_recipient", "Give a user, a role or an e-mail address.");
    if (n.Link is not null && !Links.IsSafe(n.Link)) throw AppException.Invalid("bad_link", "Links must be http, https or a path starting with /.");
    if (await db.Notifications.AnyAsync(x => x.Id == n.Id, ct)) return Results.Ok();
    var t = await templates.FindAsync(n.TemplateKey, ct) ?? throw AppException.Invalid("unknown_template", $"No template '{n.TemplateKey}'.");
    db.Notifications.Add(new Notification
    {
        Id = n.Id, Application = caller.Application, UserId = n.UserId, Role = n.Role, Email = n.Email, Link = n.Link,
        TitleEn = Templates.Fill(t.TitleEn, n.Data, 400), TitleAr = Templates.Fill(t.TitleAr, n.Data, 400),
        BodyEn = Templates.Fill(t.BodyEn, n.Data), BodyAr = Templates.Fill(t.BodyAr, n.Data),
        CreatedAt = DateTime.UtcNow, NextAttemptAt = DateTime.UtcNow,
        EmailState = n.Email is not null && EmailSettings.Enabled(config) ? EmailState.Pending : EmailState.None,
    });
    await db.SaveChangesAsync(ct);
    return Results.Created();
}).RequireAuthorization(Policies.Service);

api.MapGet("/mine", async (NotificationsDb db, CurrentUser user, CancellationToken ct, int page = 1, int pageSize = 10) =>
    await db.For(user).OrderByDescending(n => n.CreatedAt).ThenBy(n => n.Id)
        .Select(n => new MyNotification(n.Id, n.TitleEn, n.TitleAr, n.BodyEn, n.BodyAr, n.Link, n.CreatedAt,
            db.Reads.Any(r => r.NotificationId == n.Id && r.UserId == user.Id)))
        .ToPagedAsync(page, pageSize, ct)).RequireAuthorization(Policies.User);

api.MapGet("/mine/unread-count", async (NotificationsDb db, CurrentUser user, CancellationToken ct) =>
    new { count = await db.For(user).CountAsync(n => !db.Reads.Any(r => r.NotificationId == n.Id && r.UserId == user.Id), ct) })
    .RequireAuthorization(Policies.User);

api.MapPost("/mine/read", async (Guid[] ids, NotificationsDb db, CurrentUser user, CancellationToken ct) =>
{
    var unread = await db.For(user)
        .Where(n => ids.Contains(n.Id) && !db.Reads.Any(r => r.NotificationId == n.Id && r.UserId == user.Id))
        .Select(n => n.Id).ToListAsync(ct);
    db.Reads.AddRange(unread.Select(id => new NotificationRead { NotificationId = id, UserId = user.Id }));
    await db.SaveChangesAsync(ct);
    return Results.NoContent();
}).RequireAuthorization(Policies.User);

var admin = app.MapGroup("/api/templates").WithTags("Templates").RequireAuthorization(Policies.Admin);
admin.MapGet("/", (NotificationsDb db, CancellationToken ct) => db.Templates.AsNoTracking().OrderBy(t => t.TemplateKey).ToListAsync(ct));
admin.MapPut("/{key}", async (string key, TemplateInput t, NotificationsDb db, CancellationToken ct) =>
{
    var row = await db.Templates.FindAsync([key], ct);
    if (row is null)
    {
        row = new NotificationTemplate { TemplateKey = key };
        db.Templates.Add(row);
    }
    (row.TitleEn, row.TitleAr, row.BodyEn, row.BodyAr) = (t.TitleEn, t.TitleAr, t.BodyEn, t.BodyAr);
    await db.SaveChangesAsync(ct);
    return Results.NoContent();
});

await app.RunPlatformServiceAsync<NotificationsDb>(args);
