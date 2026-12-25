using System.Security.Cryptography;
using FilesService;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Platform.Clients;
using Platform.ServiceKit;

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformService<FilesDb>();
builder.Services.AddValidation();
var maxBytes = builder.Configuration.GetValue("Files:MaxMegabytes", 20) * 1024L * 1024L;
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = maxBytes + 64 * 1024);
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = maxBytes + 64 * 1024);
builder.Services.AddSingleton<FileStore>();
builder.Services.AddHostedService<UnlinkedFileCleanup>();
switch (builder.Configuration["Files:Scanner"])
{
    case "ClamAv": builder.Services.AddSingleton<IVirusScanner, ClamAvScanner>(); break;
    case "None": builder.Services.AddSingleton<IVirusScanner, NoScanner>(); break;
    default: throw new InvalidOperationException("Set Files:Scanner to ClamAv, or to None to accept unscanned files.");
}
builder.Services.AddHealthChecks()
    .AddCheck<StorageHealthCheck>("storage", timeout: TimeSpan.FromSeconds(5))
    .AddCheck<ScannerHealthCheck>("virusScanner", timeout: TimeSpan.FromSeconds(5));
var app = builder.Build();
app.UsePlatformService();

var api = app.MapGroup("/api/files").WithTags("Files");

// Bearer tokens, not cookies, so antiforgery does not apply.
api.MapPost("/", async (IFormFile file, FilesDb db, FileStore store, IVirusScanner scanner, CurrentUser user, CancellationToken ct) =>
{
    if (file.Length == 0) throw AppException.Invalid("file_empty", "The file is empty.");
    if (file.Length > maxBytes) throw new AppException(413, "file_too_large", $"Files are limited to {maxBytes / 1024 / 1024} MB.");
    var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
    if (name.Length is 0 or > 200) throw AppException.Invalid("file_name", "The file name is missing or too long.");

    await using var content = file.OpenReadStream();
    var contentType = await FileTypes.DetectAsync(name, content, ct)
        ?? throw AppException.Invalid("file_type", "This file type is not allowed, or the content does not match its extension.");
    content.Position = 0;
    var scan = await scanner.ScanAsync(content, ct);
    if (scan == ScanStatus.Infected) throw AppException.Invalid("file_infected", "The file contains a virus.");
    content.Position = 0;
    var hash = Convert.ToHexString(await SHA256.HashDataAsync(content, ct));
    content.Position = 0;

    var record = new StoredFile
    {
        Id = Guid.NewGuid(), OwnerId = user.Id, FileName = name, ContentType = contentType, SizeBytes = file.Length,
        Sha256 = hash, ScanStatus = scan, UploadedAt = DateTime.UtcNow,
    };
    await store.SaveAsync(record.Id, content, ct);
    db.Files.Add(record);
    try { await db.SaveChangesAsync(ct); }
    catch { store.Delete(record.Id); throw; }
    return Results.Created($"/api/files/{record.Id}", record.ToDto());
}).RequireAuthorization(Policies.User).DisableAntiforgery();

// A portal claims the file for one of its records. From then on only that portal can read it,
// and the portal decides which of its users may download it.
api.MapPost("/{id:guid}/link", async (Guid id, LinkFile link, FilesDb db, CurrentUser caller, CancellationToken ct) =>
{
    var f = await db.Files.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == link.OwnerId, ct) ?? throw AppException.NotFound();
    if (f.Application is null)
    {
        (f.Application, f.LinkedTo) = (caller.Application, link.Reference);
        await db.SaveChangesAsync(ct);
    }
    else if (f.Application != caller.Application || f.LinkedTo != link.Reference)
        throw AppException.Conflict("file_in_use", "The file already belongs to another record.");
    return f.ToDto();
}).RequireAuthorization(Policies.Service);

api.MapGet("/{id:guid}/content", async (Guid id, FilesDb db, FileStore store, CurrentUser caller, CancellationToken ct) =>
{
    var f = await db.Files.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
    var allowed = f is not null && (caller.IsApp ? f.Application == caller.Application : f.OwnerId == caller.Id);
    if (!allowed) throw AppException.NotFound();
    return Results.File(store.Open(id), f!.ContentType, f.FileName);
});

api.MapDelete("/{id:guid}", async (Guid id, FilesDb db, FileStore store, CurrentUser user, CancellationToken ct) =>
{
    var removed = await db.Files.Where(x => x.Id == id && x.OwnerId == user.Id && x.Application == null).ExecuteDeleteAsync(ct);
    if (removed == 0) throw AppException.NotFound();
    store.Delete(id);
    return Results.NoContent();
}).RequireAuthorization(Policies.User);

await app.RunPlatformServiceAsync<FilesDb>(args);
