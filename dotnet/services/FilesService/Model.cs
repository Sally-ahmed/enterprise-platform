using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Platform.Clients;
using Platform.ServiceKit;

namespace FilesService;

public enum ScanStatus { Clean, NotScanned, Infected }

public class StoredFile
{
    public Guid Id { get; set; }
    [MaxLength(100)] public string OwnerId { get; set; } = "";
    /// <summary>Set when a portal links the file. Unlinked files are removed after a day.</summary>
    [MaxLength(100), ConcurrencyCheck] public string? Application { get; set; }
    [MaxLength(100)] public string? LinkedTo { get; set; }
    [MaxLength(200)] public string FileName { get; set; } = "";
    [MaxLength(100)] public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    [MaxLength(64)] public string Sha256 { get; set; } = "";
    public ScanStatus ScanStatus { get; set; }
    public DateTime UploadedAt { get; set; }
    public FileInfoDto ToDto() => new(Id, FileName, ContentType, SizeBytes, ScanStatus.ToString(), UploadedAt);
}

public class FilesDb(DbContextOptions<FilesDb> o) : PlatformDbContext(o)
{
    public DbSet<StoredFile> Files => Set<StoredFile>();
    protected override void Configure(ModelBuilder b) => b.Entity<StoredFile>().HasIndex(x => new { x.Application, x.UploadedAt });
}
