using Microsoft.EntityFrameworkCore;
using Platform.ServiceKit;
using SamplePortal.Api.PurchaseRequests;

namespace SamplePortal.Api;

public class PortalDb(DbContextOptions<PortalDb> o) : PlatformDbContext(o)
{
    public DbSet<PurchaseRequest> Requests => Set<PurchaseRequest>();

    protected override void Configure(ModelBuilder b)
    {
        b.Entity<PurchaseRequest>().Ignore(x => x.Number).Ignore(x => x.IsEditable);
        b.Entity<PurchaseRequest>().HasIndex(x => x.RequesterId);
        b.Entity<PurchaseRequest>().HasIndex(x => x.Status);
        b.Entity<PurchaseRequest>().HasMany(x => x.Attachments).WithOne().HasForeignKey(x => x.PurchaseRequestId);
    }
}
