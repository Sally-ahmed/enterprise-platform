using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FilesService;

/// <summary>Stores content on a folder: a persistent volume on OpenShift, a shared folder on VMs.</summary>
public class FileStore
{
    private readonly string _root;

    public FileStore(IConfiguration config)
    {
        _root = Path.GetFullPath(config["Files:Root"] ?? throw new InvalidOperationException("Missing setting Files:Root."));
        Directory.CreateDirectory(_root);
    }

    /// <summary>Proves the folder can be written to, and returns the free space in bytes.</summary>
    public async Task<long> ProbeAsync(CancellationToken ct)
    {
        var probe = Path.Combine(_root, $".probe-{Guid.NewGuid():N}");
        await File.WriteAllTextAsync(probe, "ok", ct);
        File.Delete(probe);
        return new DriveInfo(_root).AvailableFreeSpace;
    }

    // Paths come only from the generated id, never from the user's file name.
    private string PathOf(Guid id)
    {
        var n = id.ToString("N");
        return Path.Combine(_root, n[..2], n);
    }

    public async Task SaveAsync(Guid id, Stream content, CancellationToken ct)
    {
        var path = PathOf(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var target = File.Create(path);
        await content.CopyToAsync(target, ct);
    }

    public Stream Open(Guid id) => File.OpenRead(PathOf(id));
    public void Delete(Guid id) => File.Delete(PathOf(id));
}

/// <summary>Allowed types. The content must match the extension, so a renamed program is refused.</summary>
public static class FileTypes
{
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];
    private static readonly Dictionary<string, (string ContentType, byte[] Signature)> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = ("application/pdf", "%PDF-"u8.ToArray()),
        [".png"] = ("image/png", [0x89, 0x50, 0x4E, 0x47]),
        [".jpg"] = ("image/jpeg", [0xFF, 0xD8, 0xFF]),
        [".jpeg"] = ("image/jpeg", [0xFF, 0xD8, 0xFF]),
        [".docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", Zip),
        [".xlsx"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Zip),
    };

    public static async Task<string?> DetectAsync(string fileName, Stream content, CancellationToken ct)
    {
        if (!Allowed.TryGetValue(Path.GetExtension(fileName), out var type)) return null;
        var head = new byte[type.Signature.Length];
        var read = await content.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
        return read == head.Length && head.AsSpan().SequenceEqual(type.Signature) ? type.ContentType : null;
    }
}

public interface IVirusScanner
{
    Task<ScanStatus> ScanAsync(Stream content, CancellationToken ct);
    /// <summary>Throws if the scanner cannot be used.</summary>
    Task PingAsync(CancellationToken ct);
}

public class NoScanner : IVirusScanner
{
    public Task<ScanStatus> ScanAsync(Stream content, CancellationToken ct) => Task.FromResult(ScanStatus.NotScanned);
    public Task PingAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>ClamAV over its INSTREAM protocol. If the scanner is unreachable the upload fails; nothing is let through unscanned.</summary>
public class ClamAvScanner(IConfiguration config) : IVirusScanner
{
    public async Task<ScanStatus> ScanAsync(Stream content, CancellationToken ct)
    {
        using var tcp = await ConnectAsync(ct);
        await using var net = tcp.GetStream();
        await net.WriteAsync("zINSTREAM\0"u8.ToArray(), ct);
        var buffer = new byte[64 * 1024];
        var size = new byte[4];
        int read;
        while ((read = await content.ReadAsync(buffer, ct)) > 0)
        {
            BinaryPrimitives.WriteInt32BigEndian(size, read);
            await net.WriteAsync(size, ct);
            await net.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        await net.WriteAsync(new byte[4], ct);
        using var reader = new StreamReader(net, Encoding.ASCII);
        var reply = (await reader.ReadToEndAsync(ct)).TrimEnd('\0', '\n');
        if (reply.EndsWith(" OK")) return ScanStatus.Clean;
        if (reply.EndsWith(" FOUND")) return ScanStatus.Infected;
        throw new InvalidOperationException($"Virus scanner error: {reply}");
    }

    public async Task PingAsync(CancellationToken ct)
    {
        using var tcp = await ConnectAsync(ct);
        await using var net = tcp.GetStream();
        await net.WriteAsync("zPING\0"u8.ToArray(), ct);
        using var reader = new StreamReader(net, Encoding.ASCII);
        var reply = await reader.ReadToEndAsync(ct);
        if (!reply.StartsWith("PONG")) throw new InvalidOperationException("The virus scanner gave an unexpected answer.");
    }

    private async Task<TcpClient> ConnectAsync(CancellationToken ct)
    {
        var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(config["Files:ClamAvHost"] ?? "localhost", config.GetValue("Files:ClamAvPort", 3310), ct);
            return tcp;
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }
}

public class StorageHealthCheck(FileStore store) : IHealthCheck
{
    private const long Gigabyte = 1024 * 1024 * 1024;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var free = await store.ProbeAsync(cancellationToken);
            var data = new Dictionary<string, object> { ["freeGigabytes"] = free / Gigabyte };
            return free < Gigabyte ? HealthCheckResult.Degraded("Less than 1 GB is free.", data: data) : HealthCheckResult.Healthy(data: data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return HealthCheckResult.Unhealthy("The file folder cannot be written to."); }
    }
}

/// <summary>Degraded, not down: downloads still work without the scanner, but uploads are refused.</summary>
public class ScannerHealthCheck(IVirusScanner scanner) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (scanner is NoScanner) return HealthCheckResult.Healthy("Scanning is switched off.");
        try
        {
            await scanner.PingAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception e) when (e is SocketException or IOException or InvalidOperationException or OperationCanceledException)
        {
            return HealthCheckResult.Degraded("The virus scanner cannot be reached. Uploads are refused.");
        }
    }
}

public class UnlinkedFileCleanup(IServiceScopeFactory scopes, FileStore store, ILogger<UnlinkedFileCleanup> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<FilesDb>();
                var before = DateTime.UtcNow.AddDays(-1);
                var ids = await db.Files.Where(f => f.Application == null && f.UploadedAt < before).Select(f => f.Id).Take(500).ToListAsync(stoppingToken);
                foreach (var id in ids)
                    if (await db.Files.Where(f => f.Id == id && f.Application == null).ExecuteDeleteAsync(stoppingToken) == 1) store.Delete(id);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogError(e, "Cleanup of unlinked files failed"); }
        }
    }
}
