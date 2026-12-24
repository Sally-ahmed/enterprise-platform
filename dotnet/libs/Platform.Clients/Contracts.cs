using System.ComponentModel.DataAnnotations;

namespace Platform.Clients;

public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

/// <summary>A person, identified by the Entra object id ("oid"). Never key on e-mail: it can change.</summary>
public record PersonRef([Required, MaxLength(100)] string Id, [Required, MaxLength(200)] string Name, [MaxLength(320)] string? Email);

// ---- Audit ----
public record AuditEventDto(
    Guid Id, DateTime At, [Required, MaxLength(100)] string ActorId, [Required, MaxLength(200)] string ActorName, [Required, MaxLength(100)] string Action,
    [Required, MaxLength(100)] string EntityType, [Required, MaxLength(100)] string EntityId, string? Details, [MaxLength(64)] string? TraceId, string? Application = null);

// ---- Notifications ----
/// <summary>Address a person (UserId), everyone holding a role (Role), and/or a mailbox (Email).</summary>
public record SendNotification(
    Guid Id, [Required, MaxLength(100)] string TemplateKey, [MaxLength(100)] string? UserId, [MaxLength(100)] string? Role, [MaxLength(320)] string? Email,
    Dictionary<string, string> Data, [MaxLength(500)] string? Link);

// ---- Files ----
public record FileInfoDto(Guid Id, string FileName, string ContentType, long Size, string ScanStatus, DateTime UploadedAt);
public record LinkFile([Required, MaxLength(100)] string OwnerId, [Required, MaxLength(100)] string Reference);

// ---- Approvals ----
public enum ApprovalStatus { Pending, Approved, Rejected, Returned }
public enum ApprovalDecision { Approve, Reject, Return }

/// <summary>Id is chosen by the caller, so a retried submit never creates a second request.</summary>
public record SubmitApproval(
    Guid Id, [Required, MaxLength(100)] string DefinitionKey, [Required, MaxLength(100)] string Reference, [Required, MaxLength(300)] string Title, PersonRef Requester,
    [MaxLength(500)] string? Link, Dictionary<string, PersonRef>? Assignees = null);

public record ApprovalStepDto(
    int Order, string NameEn, string NameAr, string? AssigneeName, string? AssigneeRole,
    ApprovalDecision? Decision, string? DecidedBy, DateTime? DecidedAt, string? Comment);

public record ApprovalDto(
    Guid Id, string Application, string DefinitionKey, string Reference, string Title, string? Link,
    PersonRef Requester, ApprovalStatus Status, int CurrentStep, int Version, DateTime CreatedAt,
    DateTime? CompletedAt, IReadOnlyList<ApprovalStepDto> Steps, bool CanDecide);

public record ApprovalStatusDto(Guid Id, ApprovalStatus Status, DateTime? CompletedAt);
