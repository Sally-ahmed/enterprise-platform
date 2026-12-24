using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Platform.Clients;
using Platform.ServiceKit;

namespace SamplePortal.Api.PurchaseRequests;

public enum RequestStatus { Draft, InApproval, Approved, Rejected, Returned }

public class PurchaseRequest
{
    public int Id { get; set; }
    /// <summary>Links this record to its files in the shared files service.</summary>
    public Guid FilesKey { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(50)] public string Department { get; set; } = "";
    [Precision(18, 2)] public decimal Amount { get; set; }
    [MaxLength(2000)] public string Justification { get; set; } = "";
    public RequestStatus Status { get; set; }
    [MaxLength(100)] public string RequesterId { get; set; } = "";
    [MaxLength(200)] public string RequesterName { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid? ApprovalId { get; set; }
    [ConcurrencyCheck] public int Version { get; set; }
    public List<RequestAttachment> Attachments { get; set; } = [];

    public string Number => $"PR-{Id:D6}";
    public bool IsEditable => Status is RequestStatus.Draft or RequestStatus.Returned;
}

public class RequestAttachment
{
    [Key] public Guid FileId { get; set; }
    public int PurchaseRequestId { get; set; }
    [MaxLength(200)] public string FileName { get; set; } = "";
    [MaxLength(100)] public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
}

public record RequestInput(
    [Required, MaxLength(200)] string Title,
    [Required, MaxLength(50)] string Department,
    [Range(0.01, 1_000_000_000)] decimal Amount,
    [Required, MaxLength(2000)] string Justification,
    [MaxLength(10)] Guid[] AttachmentIds,
    int Version = 0);

public record RequestRow(int Id, string Number, string Title, string Department, decimal Amount, RequestStatus Status, string RequesterId, string RequesterName, string Justification, DateTime CreatedAt);
public record AttachmentDto(Guid FileId, string FileName, long Size);
public record RequestDetail(RequestRow Request, int Version, bool CanEdit, IReadOnlyList<AttachmentDto> Attachments, Guid? ApprovalId, ApprovalDto? Approval);
/// <summary>From is inclusive and To exclusive, both as UTC instants worked out by the browser.</summary>
public record RequestFilter(
    RequestStatus? Status, string? Department, string? Search, DateTime? From, DateTime? To, decimal? MinAmount, decimal? MaxAmount, string? Sort, bool? Desc);
public record StatusTotal(RequestStatus Status, int Count, decimal Amount);
public record DepartmentTotal(string Department, int Count, decimal Amount);
public record Summary(IReadOnlyList<StatusTotal> ByStatus, IReadOnlyList<DepartmentTotal> ByDepartment);
