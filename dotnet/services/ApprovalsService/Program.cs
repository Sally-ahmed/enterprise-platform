using ApprovalsService;
using Microsoft.EntityFrameworkCore;
using Platform.Clients;
using Platform.ServiceKit;

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformService<ApprovalsDb>(sendsMessages: true);
builder.Services.AddValidation();
builder.Services.AddScoped<ApprovalEngine>();
var app = builder.Build();
app.UsePlatformService();

var api = app.MapGroup("/api").WithTags("Approvals");

api.MapPost("/requests", async (SubmitApproval s, ApprovalEngine engine, CurrentUser caller, CancellationToken ct) =>
    await engine.SubmitAsync(s, caller.Application, ct) ? Results.Created($"/api/requests/{s.Id}", null) : Results.Ok())
    .RequireAuthorization(Policies.Service);

api.MapPost("/requests/status-query", async (Guid[] ids, ApprovalsDb db, CurrentUser caller, CancellationToken ct) =>
{
    if (ids.Length > 200) throw AppException.Invalid("too_many", "Ask for at most 200 requests at a time.");
    var application = caller.Application;
    return Results.Ok(await db.Requests.Where(r => r.Application == application && ids.Contains(r.Id))
        .Select(r => new ApprovalStatusDto(r.Id, r.Status, r.CompletedAt)).ToListAsync(ct));
}).RequireAuthorization(Policies.Service);

api.MapGet("/requests/{id:guid}", async (Guid id, ApprovalsDb db, CurrentUser caller, CancellationToken ct) =>
{
    var r = await db.Requests.AsNoTracking().Include(x => x.Steps).SingleOrDefaultAsync(x => x.Id == id, ct);
    if (r is null || !r.IsVisibleTo(caller)) throw AppException.NotFound();
    return r.ToDto(caller);
});

api.MapGet("/inbox", async (ApprovalsDb db, CurrentUser user, CancellationToken ct, int page = 1, int pageSize = 20) =>
{
    var rows = await db.InboxOf(user).OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).ToPagedAsync(page, pageSize, ct);
    return new PagedResult<ApprovalDto>([.. rows.Items.Select(r => r.ToDto(user))], rows.Total, rows.Page, rows.PageSize);
}).RequireAuthorization(Policies.User);

api.MapGet("/inbox/count", async (ApprovalsDb db, CurrentUser user, CancellationToken ct) => new { count = await db.InboxOf(user).CountAsync(ct) })
    .RequireAuthorization(Policies.User);

api.MapPost("/requests/{id:guid}/decision", async (Guid id, DecisionInput input, ApprovalEngine engine, CurrentUser user, CancellationToken ct) =>
    (await engine.DecideAsync(id, input, user, ct)).ToDto(user)).RequireAuthorization(Policies.User);

var admin = api.MapGroup("/definitions").RequireAuthorization(Policies.Admin);
admin.MapGet("/", (ApprovalsDb db, CancellationToken ct) => db.Definitions.AsNoTracking().OrderBy(d => d.DefinitionKey).ToListAsync(ct));
admin.MapPut("/{key}", async (string key, DefinitionInput input, ApprovalEngine engine, CancellationToken ct) =>
{
    await engine.SaveDefinitionAsync(key, input, ct);
    return Results.NoContent();
});

await app.RunPlatformServiceAsync<ApprovalsDb>(args);
