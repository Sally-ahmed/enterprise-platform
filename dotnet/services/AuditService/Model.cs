using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Platform.Clients;
using Platform.ServiceKit;

namespace AuditService;

public record AuditFilter(string? Application, string? EntityType, string? EntityId, string? ActorId, DateTime? From, DateTime? To);

public class AuditEvent
{
    public Guid Id { get; set; }
    public DateTime At { get; set; }
    public DateTime ReceivedAt { get; set; }
    [MaxLength(100)] public string Application { get; set; } = "";
    [MaxLength(100)] public string ActorId { get; set; } = "";
    [MaxLength(200)] public string ActorName { get; set; } = "";
    [MaxLength(100)] public string Action { get; set; } = "";
    [MaxLength(100)] public string EntityType { get; set; } = "";
    [MaxLength(100)] public string EntityId { get; set; } = "";
    public string? Details { get; set; }
    [MaxLength(64)] public string? TraceId { get; set; }
}

public class AuditDb(DbContextOptions<AuditDb> o) : PlatformDbContext(o)
{
    public DbSet<AuditEvent> Events => Set<AuditEvent>();

    protected override void Configure(ModelBuilder b)
    {
        b.Entity<AuditEvent>().HasIndex(x => x.At);
        b.Entity<AuditEvent>().HasIndex(x => new { x.EntityType, x.EntityId });
    }

    public IQueryable<AuditEventDto> Search(AuditFilter f)
    {
        var q = Events.AsNoTracking();
        if (f.Application is not null) q = q.Where(x => x.Application == f.Application);
        if (f.EntityType is not null) q = q.Where(x => x.EntityType == f.EntityType);
        if (f.EntityId is not null) q = q.Where(x => x.EntityId == f.EntityId);
        if (f.ActorId is not null) q = q.Where(x => x.ActorId == f.ActorId);
        if (f.From is { } from) q = q.Where(x => x.At >= from);
        if (f.To is { } to) q = q.Where(x => x.At < to);
        return q.OrderByDescending(x => x.At).ThenBy(x => x.Id).Select(x => new AuditEventDto(
            x.Id, x.At, x.ActorId, x.ActorName, x.Action, x.EntityType, x.EntityId, x.Details, x.TraceId, x.Application));
    }
}
