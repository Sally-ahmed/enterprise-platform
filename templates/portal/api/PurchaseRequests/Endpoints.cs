using Microsoft.EntityFrameworkCore;
using Platform.Clients;
using Platform.ServiceKit;

namespace SamplePortal.Api.PurchaseRequests;

public record SubmitInput(int Version);

public static class Endpoints
{
    public static void MapPurchaseRequests(this WebApplication app)
    {
        var api = app.MapGroup("/api/purchase-requests").WithTags("Purchase requests").RequireAuthorization(Policies.User);

        api.MapGet("/", async ([AsParameters] RequestFilter f, PurchaseRequestService s, CancellationToken ct, int page = 1, int pageSize = 20) =>
        {
            var result = await s.Search(f).ToPagedAsync(page, pageSize, ct);
            return new PagedResult<RequestRow>([.. result.Items.Select(PurchaseRequestService.ToRow)], result.Total, result.Page, result.PageSize);
        });

        api.MapGet("/export", async ([AsParameters] RequestFilter f, PurchaseRequestService s, CancellationToken ct, string? lang = "en") =>
        {
            var rows = await s.Search(f).Take(ExcelExport.MaxRows + 1).ToListAsync(ct);
            return ExcelExport.File("purchase-requests", lang, rows,
                new("Number", "الرقم", r => r.Number),
                new("Title", "العنوان", r => r.Title),
                new("Department", "الإدارة", r => r.Department),
                new("Amount", "المبلغ", r => r.Amount, "#,##0.00"),
                new("Status", "الحالة", r => r.Status.ToString()),
                new("Requester", "مقدم الطلب", r => r.RequesterName),
                new("Created (UTC)", "تاريخ الإنشاء (UTC)", r => r.CreatedAt, "yyyy-mm-dd hh:mm"));
        });

        api.MapGet("/summary", (PurchaseRequestService s, CancellationToken ct) => s.SummaryAsync(ct));
        api.MapGet("/{id:int}", (int id, PurchaseRequestService s, CancellationToken ct) => s.GetAsync(id, ct));

        api.MapPost("/", async (RequestInput input, PurchaseRequestService s, CancellationToken ct) =>
        {
            var id = await s.CreateAsync(input, ct);
            return Results.Created($"/api/purchase-requests/{id}", new { id });
        });

        api.MapPut("/{id:int}", async (int id, RequestInput input, PurchaseRequestService s, CancellationToken ct) =>
        {
            await s.UpdateAsync(id, input, ct);
            return Results.NoContent();
        });

        api.MapPost("/{id:int}/submit", async (int id, SubmitInput input, PurchaseRequestService s, CancellationToken ct) =>
        {
            await s.SubmitAsync(id, input.Version, ct);
            return Results.NoContent();
        });

        api.MapGet("/{id:int}/attachments/{fileId:guid}", async (int id, Guid fileId, PurchaseRequestService s, CancellationToken ct) =>
        {
            var (content, info) = await s.OpenAttachmentAsync(id, fileId, ct);
            return Results.File(content, info.ContentType, info.FileName);
        });
    }
}
