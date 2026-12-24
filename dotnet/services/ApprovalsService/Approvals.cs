using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Platform.Clients;
using Platform.ServiceKit;

namespace ApprovalsService;

public record DecisionInput(ApprovalDecision Decision, [MaxLength(1000)] string? Comment, int Version);
public record DefinitionInput([Required, MinLength(1)] StepDefinition[] Steps);

/// <summary>
/// One step. Role: anyone holding it can decide. Assignee: a name such as "manager" that the portal
/// resolves to a person when it submits. Exactly one of the two is set.
/// </summary>
public class StepDefinition
{
    [Required, MaxLength(200)] public string NameEn { get; set; } = "";
    [Required, MaxLength(200)] public string NameAr { get; set; } = "";
    [MaxLength(100)] public string? Role { get; set; }
    [MaxLength(100)] public string? Assignee { get; set; }
    /// <summary>Optional shared mailbox told about role steps.</summary>
    [MaxLength(320)] public string? NotifyEmail { get; set; }
}

public class ApprovalDefinition
{
    [Key, MaxLength(100)] public string DefinitionKey { get; set; } = "";
    public string Steps { get; set; } = "";
}

public class ApprovalRequest
{
    public Guid Id { get; set; }
    [MaxLength(100)] public string Application { get; set; } = "";
    [MaxLength(100)] public string DefinitionKey { get; set; } = "";
    [MaxLength(100)] public string Reference { get; set; } = "";
    [MaxLength(300)] public string Title { get; set; } = "";
    [MaxLength(500)] public string? Link { get; set; }
    [MaxLength(100)] public string RequesterId { get; set; } = "";
    [MaxLength(200)] public string RequesterName { get; set; } = "";
    [MaxLength(320)] public string? RequesterEmail { get; set; }
    public ApprovalStatus Status { get; set; }
    public int CurrentStep { get; set; }
    [ConcurrencyCheck] public int Version { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public List<ApprovalStep> Steps { get; set; } = [];

    public ApprovalStep Current => Steps.Single(s => s.StepOrder == CurrentStep);

    /// <summary>The requester can never decide their own request, whatever roles they hold.</summary>
    public bool CanDecide(CurrentUser u) =>
        Status == ApprovalStatus.Pending && !u.IsApp && u.Id != RequesterId && Current.IsAssignedTo(u);

    public bool IsVisibleTo(CurrentUser u) => u.IsApp
        ? u.Application == Application
        : u.Id == RequesterId || u.IsInRole(PlatformRoles.Admin) || Steps.Any(s => s.DecidedById == u.Id || s.IsAssignedTo(u));

    public ApprovalDto ToDto(CurrentUser u) => new(Id, Application, DefinitionKey, Reference, Title, Link,
        new(RequesterId, RequesterName, RequesterEmail), Status, CurrentStep, Version, CreatedAt, CompletedAt,
        [.. Steps.OrderBy(s => s.StepOrder).Select(s => new ApprovalStepDto(s.StepOrder, s.NameEn, s.NameAr, s.AssigneeName, s.AssigneeRole,
            s.Decision, s.DecidedByName, s.DecidedAt, s.Remarks))], CanDecide(u));
}

/// <summary>Copied from the definition at submit, so changing a definition never alters requests in progress.</summary>
public class ApprovalStep
{
    public Guid ApprovalRequestId { get; set; }
    public int StepOrder { get; set; }
    [MaxLength(200)] public string NameEn { get; set; } = "";
    [MaxLength(200)] public string NameAr { get; set; } = "";
    [MaxLength(100)] public string? AssigneeRole { get; set; }
    [MaxLength(100)] public string? AssigneeId { get; set; }
    [MaxLength(200)] public string? AssigneeName { get; set; }
    [MaxLength(320)] public string? NotifyEmail { get; set; }
    public ApprovalDecision? Decision { get; set; }
    [MaxLength(100)] public string? DecidedById { get; set; }
    [MaxLength(200)] public string? DecidedByName { get; set; }
    public DateTime? DecidedAt { get; set; }
    [MaxLength(1000)] public string? Remarks { get; set; }

    public bool IsAssignedTo(CurrentUser u) =>
        AssigneeId is not null ? AssigneeId == u.Id : AssigneeRole is not null && u.IsInRole(AssigneeRole);
}

public class ApprovalsDb(DbContextOptions<ApprovalsDb> o) : PlatformDbContext(o)
{
    public DbSet<ApprovalRequest> Requests => Set<ApprovalRequest>();
    public DbSet<ApprovalDefinition> Definitions => Set<ApprovalDefinition>();

    protected override void Configure(ModelBuilder b)
    {
        b.Entity<ApprovalRequest>().HasMany(x => x.Steps).WithOne().HasForeignKey(x => x.ApprovalRequestId);
        b.Entity<ApprovalRequest>().Ignore(x => x.Current).HasIndex(x => new { x.Status, x.CreatedAt });
        b.Entity<ApprovalStep>().HasKey(x => new { x.ApprovalRequestId, x.StepOrder });
        b.Entity<ApprovalStep>().HasIndex(x => x.AssigneeId);
        b.Entity<ApprovalStep>().HasIndex(x => x.AssigneeRole);
    }

    public IQueryable<ApprovalRequest> InboxOf(CurrentUser user)
    {
        var (id, roles) = (user.Id, user.GetRoles());
        return Requests.AsNoTracking().Include(r => r.Steps).Where(r => r.Status == ApprovalStatus.Pending && r.RequesterId != id &&
            r.Steps.Any(s => s.StepOrder == r.CurrentStep &&
                (s.AssigneeId == id || (s.AssigneeId == null && s.AssigneeRole != null && roles.Contains(s.AssigneeRole)))));
    }
}

public class ApprovalEngine(ApprovalsDb db, IConfiguration config)
{
    /// <returns>False when this request was already submitted (a retry).</returns>
    public async Task<bool> SubmitAsync(SubmitApproval s, string application, CancellationToken ct)
    {
        var existing = await db.Requests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == s.Id, ct);
        if (existing is not null)
            return existing.Application == application ? false : throw AppException.Conflict("id_in_use", "This id is already in use.");

        var request = new ApprovalRequest
        {
            Id = s.Id, Application = application, DefinitionKey = s.DefinitionKey, Reference = s.Reference, Title = s.Title, Link = s.Link,
            RequesterId = s.Requester.Id, RequesterName = s.Requester.Name, RequesterEmail = s.Requester.Email,
            Status = ApprovalStatus.Pending, CurrentStep = 1, Version = 1, CreatedAt = DateTime.UtcNow,
            Steps = [.. (await StepsOfAsync(s.DefinitionKey, ct)).Select((d, i) => NewStep(d, i + 1, s.Assignees))],
        };
        db.Requests.Add(request);
        NotifyAssignee(request);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<ApprovalRequest> DecideAsync(Guid id, DecisionInput input, CurrentUser user, CancellationToken ct)
    {
        var r = await db.Requests.Include(x => x.Steps).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (r is null || !r.IsVisibleTo(user)) throw AppException.NotFound();
        // Version catches two approvers deciding at once, and a stale page approving a step the user has not seen.
        if (r.Version != input.Version || r.Status != ApprovalStatus.Pending)
            throw AppException.Conflict("already_decided", "Someone else has already acted on this request. Refresh and try again.");
        if (!r.CanDecide(user)) throw new AppException(403, "not_assignee", "This step is not assigned to you.");
        if (input.Decision != ApprovalDecision.Approve && string.IsNullOrWhiteSpace(input.Comment))
            throw AppException.Invalid("comment_required", "Give a reason when rejecting or returning a request.");

        var step = r.Current;
        (step.Decision, step.DecidedById, step.DecidedByName, step.DecidedAt) = (input.Decision, user.Id, user.Name, DateTime.UtcNow);
        step.Remarks = string.IsNullOrWhiteSpace(input.Comment) ? null : input.Comment.Trim();
        r.Version++;

        if (input.Decision == ApprovalDecision.Approve && r.CurrentStep < r.Steps.Count)
        {
            r.CurrentStep++;
            NotifyAssignee(r);
        }
        else
        {
            r.Status = input.Decision switch
            {
                ApprovalDecision.Approve => ApprovalStatus.Approved,
                ApprovalDecision.Reject => ApprovalStatus.Rejected,
                _ => ApprovalStatus.Returned,
            };
            r.CompletedAt = DateTime.UtcNow;
            db.Notify($"approval.{r.Status.ToString().ToLowerInvariant()}", Data(r, step.Remarks), userId: r.RequesterId, email: r.RequesterEmail, link: r.Link);
        }
        db.Audit(user, $"approval.{input.Decision.ToString().ToLowerInvariant()}", "Approval", r.Id.ToString(),
            new { r.Application, r.Reference, Step = step.NameEn, step.Remarks });
        await db.SaveChangesAsync(ct);
        return r;
    }

    public async Task SaveDefinitionAsync(string key, DefinitionInput input, CancellationToken ct)
    {
        foreach (var s in input.Steps) Check(s);
        var row = await db.Definitions.FindAsync([key], ct);
        if (row is null)
        {
            row = new ApprovalDefinition { DefinitionKey = key };
            db.Definitions.Add(row);
        }
        row.Steps = JsonSerializer.Serialize(input.Steps, PlatformJson.Options);
        await db.SaveChangesAsync(ct);
    }

    private async Task<StepDefinition[]> StepsOfAsync(string key, CancellationToken ct)
    {
        var row = await db.Definitions.AsNoTracking().SingleOrDefaultAsync(d => d.DefinitionKey == key, ct);
        var steps = row is not null
            ? JsonSerializer.Deserialize<StepDefinition[]>(row.Steps, PlatformJson.Options)
            : config.GetSection($"Definitions:{key}").Get<StepDefinition[]>();
        return steps is { Length: > 0 } ? steps : throw AppException.Invalid("unknown_definition", $"No approval definition '{key}'.");
    }

    private static void Check(StepDefinition d)
    {
        if (d.Role is null == d.Assignee is null)
            throw AppException.Invalid("bad_step", $"Step '{d.NameEn}' needs either a role or an assignee, not both.");
    }

    private static ApprovalStep NewStep(StepDefinition d, int order, Dictionary<string, PersonRef>? assignees)
    {
        Check(d);
        PersonRef? person = null;
        if (d.Assignee is not null && assignees?.TryGetValue(d.Assignee, out person) != true)
            throw AppException.Invalid("missing_assignee", $"The submit must say who '{d.Assignee}' is.");
        return new ApprovalStep
        {
            StepOrder = order, NameEn = d.NameEn, NameAr = d.NameAr, AssigneeRole = d.Role,
            AssigneeId = person?.Id, AssigneeName = person?.Name, NotifyEmail = person?.Email ?? d.NotifyEmail,
        };
    }

    private void NotifyAssignee(ApprovalRequest r) =>
        db.Notify("approval.assigned", Data(r, null), userId: r.Current.AssigneeId, role: r.Current.AssigneeRole, email: r.Current.NotifyEmail, link: r.Link);

    private static Dictionary<string, string> Data(ApprovalRequest r, string? comment) => new()
    {
        ["title"] = r.Title, ["reference"] = r.Reference, ["requester"] = r.RequesterName, ["comment"] = comment ?? "",
    };
}
