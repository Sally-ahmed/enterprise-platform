using AuditService;
using Microsoft.EntityFrameworkCore;
using Platform.Clients;
using Platform.ServiceKit;

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformService<AuditDb>();
builder.Services.AddValidation();
var app = builder.Build();
app.UsePlatformService();

var api = app.MapGroup("/api/audit-events").WithTags("Audit");

// Append-only: there is deliberately no update or delete endpoint.
api.MapPost("/", async (AuditEventDto e, AuditDb db, CurrentUser caller, CancellationToken ct) =>
{
    if (await db.Events.AnyAsync(x => x.Id == e.Id, ct)) return Results.Ok();
    db.Events.Add(new AuditEvent
    {
        Id = e.Id, At = e.At, Application = caller.Application, ActorId = e.ActorId, ActorName = e.ActorName,
        Action = e.Action, EntityType = e.EntityType, EntityId = e.EntityId, Details = e.Details, TraceId = e.TraceId,
        ReceivedAt = DateTime.UtcNow,
    });
    await db.SaveChangesAsync(ct);
    return Results.Created();
}).RequireAuthorization(Policies.Service);

api.MapGet("/", ([AsParameters] AuditFilter f, AuditDb db, CancellationToken ct, int page = 1, int pageSize = 20) =>
    db.Search(f).ToPagedAsync(page, pageSize, ct)).RequireAuthorization(Policies.Auditor);

api.MapGet("/export", async ([AsParameters] AuditFilter f, AuditDb db, CancellationToken ct, string? lang = "en") =>
{
    var rows = await db.Search(f).Take(ExcelExport.MaxRows + 1).ToListAsync(ct);
    return ExcelExport.File("audit", lang, rows,
        new("Time (UTC)", "الوقت (UTC)", x => x.At, "yyyy-mm-dd hh:mm:ss"),
        new("Application", "التطبيق", x => x.Application),
        new("User", "المستخدم", x => x.ActorName),
        new("Action", "الإجراء", x => x.Action),
        new("Item type", "نوع العنصر", x => x.EntityType),
        new("Item", "العنصر", x => x.EntityId),
        new("Details", "التفاصيل", x => x.Details));
}).RequireAuthorization(Policies.Auditor);

await app.RunPlatformServiceAsync<AuditDb>(args);
