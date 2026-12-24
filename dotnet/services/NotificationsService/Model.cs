using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Platform.ServiceKit;

namespace NotificationsService;

public record MyNotification(Guid Id, string TitleEn, string TitleAr, string BodyEn, string BodyAr, string? Link, DateTime CreatedAt, bool Read);
public record TemplateInput([Required] string TitleEn, [Required] string TitleAr, [Required] string BodyEn, [Required] string BodyAr);
public enum EmailState { None, Pending, Sent, Failed }

public class Notification
{
    public Guid Id { get; set; }
    [MaxLength(100)] public string Application { get; set; } = "";
    [MaxLength(100)] public string? UserId { get; set; }
    [MaxLength(100)] public string? Role { get; set; }
    [MaxLength(320)] public string? Email { get; set; }
    [MaxLength(400)] public string TitleEn { get; set; } = "";
    [MaxLength(400)] public string TitleAr { get; set; } = "";
    public string BodyEn { get; set; } = "";
    public string BodyAr { get; set; } = "";
    [MaxLength(500)] public string? Link { get; set; }
    public DateTime CreatedAt { get; set; }
    public EmailState EmailState { get; set; }
    public int Attempts { get; set; }
    public DateTime NextAttemptAt { get; set; }
}

public class NotificationRead
{
    public Guid NotificationId { get; set; }
    [MaxLength(100)] public string UserId { get; set; } = "";
}

public class NotificationTemplate
{
    [Key, MaxLength(100)] public string TemplateKey { get; set; } = "";
    [MaxLength(300)] public string TitleEn { get; set; } = "";
    [MaxLength(300)] public string TitleAr { get; set; } = "";
    public string BodyEn { get; set; } = "";
    public string BodyAr { get; set; } = "";
}

public class NotificationsDb(DbContextOptions<NotificationsDb> o) : PlatformDbContext(o)
{
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationRead> Reads => Set<NotificationRead>();
    public DbSet<NotificationTemplate> Templates => Set<NotificationTemplate>();

    protected override void Configure(ModelBuilder b)
    {
        b.Entity<Notification>().HasIndex(x => new { x.UserId, x.CreatedAt });
        b.Entity<Notification>().HasIndex(x => new { x.Role, x.CreatedAt });
        b.Entity<Notification>().HasIndex(x => new { x.EmailState, x.NextAttemptAt });
        b.Entity<NotificationRead>().HasKey(x => new { x.NotificationId, x.UserId });
    }

    public IQueryable<Notification> For(CurrentUser user)
    {
        var (id, roles) = (user.Id, user.GetRoles());
        return Notifications.AsNoTracking().Where(n => n.UserId == id || (n.Role != null && roles.Contains(n.Role)));
    }
}
