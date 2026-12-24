using Microsoft.EntityFrameworkCore;
using Platform.Clients;
using Platform.ServiceKit;

namespace SamplePortal.Api.PurchaseRequests;

public class PurchaseRequestService(PortalDb db, CurrentUser user, FilesClient files, ApprovalsClient approvals, IConfiguration config, ILogger<PurchaseRequestService> log)
    : IApprovalTracker
{
    /// <summary>Portal role that can see everyone's requests. Give it to approvers and finance staff.</summary>
    public const string ReaderRole = "Portal.Reader";

    private IQueryable<PurchaseRequest> Visible()
    {
        if (user.IsInRole(ReaderRole)) return db.Requests;
        var me = user.Id;
        return db.Requests.Where(r => r.RequesterId == me);
    }

    public IQueryable<PurchaseRequest> Search(RequestFilter f)
    {
        var q = Visible().AsNoTracking();
        if (f.Status is { } status) q = q.Where(r => r.Status == status);
        if (!string.IsNullOrEmpty(f.Department)) q = q.Where(r => r.Department == f.Department);
        if (f.From is { } from) q = q.Where(r => r.CreatedAt >= from);
        if (f.To is { } to) q = q.Where(r => r.CreatedAt < to);
        if (f.MinAmount is { } min) q = q.Where(r => r.Amount >= min);
        if (f.MaxAmount is { } max) q = q.Where(r => r.Amount <= max);
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var term = f.Search.Trim().ToUpperInvariant();
            q = q.Where(r => r.Title.ToUpper().Contains(term) || r.RequesterName.ToUpper().Contains(term));
        }
        var desc = f.Desc ?? f.Sort is null;
        var sorted = f.Sort switch
        {
            "title" => desc ? q.OrderByDescending(r => r.Title) : q.OrderBy(r => r.Title),
            "amount" => desc ? q.OrderByDescending(r => r.Amount) : q.OrderBy(r => r.Amount),
            "department" => desc ? q.OrderByDescending(r => r.Department) : q.OrderBy(r => r.Department),
            _ => desc ? q.OrderByDescending(r => r.CreatedAt) : q.OrderBy(r => r.CreatedAt),
        };
        return sorted.ThenBy(r => r.Id);
    }

    public async Task<Summary> SummaryAsync(CancellationToken ct)
    {
        var byStatus = await Visible().GroupBy(r => r.Status)
            .Select(g => new StatusTotal(g.Key, g.Count(), g.Sum(r => r.Amount))).ToListAsync(ct);
        var byDepartment = await Visible().GroupBy(r => r.Department)
            .Select(g => new DepartmentTotal(g.Key, g.Count(), g.Sum(r => r.Amount))).ToListAsync(ct);
        return new(byStatus, [.. byDepartment.OrderByDescending(d => d.Amount)]);
    }

    public async Task<RequestDetail> GetAsync(int id, CancellationToken ct)
    {
        var r = await Visible().AsNoTracking().Include(x => x.Attachments).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound();
        return new(ToRow(r), r.Version, r.IsEditable && r.RequesterId == user.Id,
            [.. r.Attachments.Select(a => new AttachmentDto(a.FileId, a.FileName, a.SizeBytes))], r.ApprovalId, await ApprovalOfAsync(r, ct));
    }

    public async Task<int> CreateAsync(RequestInput input, CancellationToken ct)
    {
        var r = new PurchaseRequest
        {
            FilesKey = Guid.NewGuid(), Status = RequestStatus.Draft, RequesterId = user.Id, RequesterName = user.Name,
            CreatedAt = DateTime.UtcNow, Version = 1,
        };
        await ApplyAsync(r, input, ct);
        db.Requests.Add(r);
        await db.SaveChangesAsync(ct);
        return r.Id;
    }

    public async Task UpdateAsync(int id, RequestInput input, CancellationToken ct)
    {
        var r = await OwnEditableAsync(id, input.Version, ct);
        await ApplyAsync(r, input, ct);
        r.Version++;
        db.Audit(user, "purchase-request.updated", "PurchaseRequest", r.Number);
        await db.SaveChangesAsync(ct);
    }

    public async Task SubmitAsync(int id, int version, CancellationToken ct)
    {
        var r = await OwnEditableAsync(id, version, ct);
        r.Status = RequestStatus.InApproval;
        r.ApprovalId = Guid.NewGuid();
        r.Version++;
        // Saved together with the status change; delivered by the outbox even if the approvals service is down right now.
        db.SubmitApproval(new SubmitApproval(r.ApprovalId.Value, "purchase-request", r.Number, r.Title, user.Person, $"{config["Web:PublicUrl"]?.TrimEnd('/')}/requests/{r.Id}"));
        db.Audit(user, "purchase-request.submitted", "PurchaseRequest", r.Number, new { r.Amount, r.Department });
        await db.SaveChangesAsync(ct);
    }

    public async Task<(Stream Content, RequestAttachment Info)> OpenAttachmentAsync(int id, Guid fileId, CancellationToken ct)
    {
        var a = await Visible().Where(r => r.Id == id).SelectMany(r => r.Attachments).AsNoTracking()
            .SingleOrDefaultAsync(x => x.FileId == fileId, ct) ?? throw AppException.NotFound();
        return (await files.OpenAsync(fileId, ct), a);
    }

    public Task<List<Guid>> GetOpenAsync(CancellationToken ct) =>
        db.Requests.Where(r => r.Status == RequestStatus.InApproval && r.ApprovalId != null).Select(r => r.ApprovalId!.Value).ToListAsync(ct);

    public Task CompleteAsync(Guid approvalId, ApprovalStatus result, CancellationToken ct)
    {
        var status = result switch
        {
            ApprovalStatus.Approved => RequestStatus.Approved,
            ApprovalStatus.Rejected => RequestStatus.Rejected,
            _ => RequestStatus.Returned,
        };
        return db.Requests.Where(r => r.ApprovalId == approvalId && r.Status == RequestStatus.InApproval)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, status).SetProperty(r => r.Version, r => r.Version + 1), ct);
    }

    public static RequestRow ToRow(PurchaseRequest r) =>
        new(r.Id, r.Number, r.Title, r.Department, r.Amount, r.Status, r.RequesterId, r.RequesterName, r.Justification, r.CreatedAt);

    private async Task<PurchaseRequest> OwnEditableAsync(int id, int version, CancellationToken ct)
    {
        var me = user.Id;
        var r = await db.Requests.Include(x => x.Attachments).SingleOrDefaultAsync(x => x.Id == id && x.RequesterId == me, ct) ?? throw AppException.NotFound();
        if (!r.IsEditable) throw AppException.Conflict("not_editable", "This request can no longer be changed.");
        if (r.Version != version) throw AppException.Conflict("changed_elsewhere", "This request was changed elsewhere. Reload it and try again.");
        return r;
    }

    private async Task ApplyAsync(PurchaseRequest r, RequestInput input, CancellationToken ct)
    {
        (r.Title, r.Department, r.Amount, r.Justification) = (input.Title.Trim(), input.Department, input.Amount, input.Justification.Trim());
        r.Attachments.RemoveAll(a => !input.AttachmentIds.Contains(a.FileId));
        foreach (var fileId in input.AttachmentIds.Distinct().Except(r.Attachments.Select(a => a.FileId)).ToList())
        {
            // The files service refuses unless this user uploaded the file.
            try
            {
                var f = await files.LinkAsync(fileId, user.Id, r.FilesKey.ToString(), ct);
                r.Attachments.Add(new RequestAttachment { FileId = f.Id, FileName = f.FileName, ContentType = f.ContentType, SizeBytes = f.Size });
            }
            catch (PlatformCallException e) when ((int)e.Status is 404 or 409)
            {
                throw AppException.Invalid("bad_attachment", "An attachment is missing or already used. Upload it again.");
            }
        }
    }

    private async Task<ApprovalDto?> ApprovalOfAsync(PurchaseRequest r, CancellationToken ct)
    {
        if (r.ApprovalId is not { } approvalId) return null;
        try { return await approvals.GetAsync(approvalId, ct); }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            // Still show the request when the approvals service is unavailable.
            log.LogWarning(e, "Could not load approval {ApprovalId}", approvalId);
            return null;
        }
    }
}
