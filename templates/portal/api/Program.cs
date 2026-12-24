using Platform.ServiceKit;
using SamplePortal.Api;
using SamplePortal.Api.PurchaseRequests;

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformService<PortalDb>(sendsMessages: true);
builder.Services.AddValidation();
builder.Services.AddScoped<PurchaseRequestService>();
builder.Services.AddScoped<IApprovalTracker>(s => s.GetRequiredService<PurchaseRequestService>());
builder.Services.AddHostedService<ApprovalSyncWorker>();
builder.AddWebHosting();

var app = builder.Build();
app.UseWebHosting();
app.UsePlatformService();
app.MapWebHosting();

app.MapGet("/api/me", (CurrentUser user) => new { user.Id, user.Name, user.Email, Roles = user.GetRoles() }).RequireAuthorization(Policies.User);
app.MapPurchaseRequests();

await app.RunPlatformServiceAsync<PortalDb>(args);
