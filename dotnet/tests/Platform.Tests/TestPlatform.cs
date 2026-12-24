using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApprovalsService;
using AuditService;
using FilesService;
using NotificationsService;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Oracle.ManagedDataAccess.Client;
using Platform.Clients;
using Platform.ServiceKit;
using SamplePortal.Api;
using SamplePortal.Api.PurchaseRequests;

namespace Platform.Tests;

/// <summary>
/// Runs the four services and the sample portal in memory, wired together as in production.
/// TEST_DB = Sqlite (default), SqlServer or Oracle; the last two read TEST_DB_ADMIN, an administrator connection string.
/// </summary>
public sealed class TestPlatform : IAsyncLifetime
{
    private readonly string _run = Guid.NewGuid().ToString("N")[..8];
    private readonly string _dir = Directory.CreateTempSubdirectory("platform-tests-").FullName;
    private readonly List<IAsyncDisposable> _hosts = [];
    private readonly Dictionary<string, Func<HttpMessageHandler>> _handlers = [];
    private static string Provider => Environment.GetEnvironmentVariable("TEST_DB") ?? "Sqlite";
    private static string Admin => Environment.GetEnvironmentVariable("TEST_DB_ADMIN") ?? throw new InvalidOperationException("Set TEST_DB_ADMIN.");

    public WebApplicationFactory<AuditDb> Audit { get; private set; } = null!;
    public WebApplicationFactory<FilesDb> Files { get; private set; } = null!;
    public WebApplicationFactory<NotificationsDb> Notifications { get; private set; } = null!;
    public WebApplicationFactory<ApprovalsDb> Approvals { get; private set; } = null!;
    public WebApplicationFactory<PortalDb> Portal { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Audit = await StartAsync<AuditDb>("audit");
        Files = await StartAsync<FilesDb>("files");
        Notifications = await StartAsync<NotificationsDb>("notifications");
        Approvals = await StartAsync<ApprovalsDb>("approvals");
        Portal = await StartAsync<PortalDb>("portal");
    }

    public async Task DisposeAsync()
    {
        foreach (var h in _hosts.AsEnumerable().Reverse()) await h.DisposeAsync();
        SqliteCleanup();
    }

    private void SqliteCleanup()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    private async Task<WebApplicationFactory<TDb>> StartAsync<TDb>(string name) where TDb : PlatformDbContext
    {
        var cs = await CreateDatabaseAsync(name);
        var factory = new WebApplicationFactory<TDb>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("Database:Provider", Provider);
            b.UseSetting("Database:ConnectionString", cs);
            b.UseSetting("Database:AutoCreate", "true");
            b.UseSetting("Files:Root", Path.Combine(_dir, "files"));
            b.ConfigureTestServices(s => s.ConfigureAll<HttpClientFactoryOptions>(o =>
                o.HttpMessageHandlerBuilderActions.Add(h =>
                {
                    if (h.Name is not null && _handlers.TryGetValue(h.Name, out var create)) h.PrimaryHandler = create();
                })));
        });
        _ = factory.Server;
        _hosts.Add(factory);
        var client = name switch
        {
            "audit" => nameof(AuditClient), "files" => nameof(FilesClient),
            "notifications" => nameof(NotificationsClient), "approvals" => nameof(ApprovalsClient), _ => name,
        };
        _handlers[client] = factory.Server.CreateHandler;
        return factory;
    }

    private async Task<string> CreateDatabaseAsync(string name)
    {
        var db = $"T{_run}_{name}".ToUpperInvariant();
        switch (Provider)
        {
            case "SqlServer":
                return new SqlConnectionStringBuilder(Admin) { InitialCatalog = db }.ConnectionString;
            case "Oracle":
                await using (var c = new OracleConnection(Admin))
                {
                    await c.OpenAsync();
                    foreach (var sql in new[] { $"CREATE USER {db} IDENTIFIED BY Test_pass123 QUOTA UNLIMITED ON USERS", $"GRANT CREATE SESSION, CREATE TABLE, CREATE SEQUENCE, CREATE TRIGGER, CREATE PROCEDURE, CREATE VIEW TO {db}" })
                    {
                        await using var cmd = c.CreateCommand();
                        cmd.CommandText = sql;
                        await cmd.ExecuteNonQueryAsync();
                    }
                }
                return new OracleConnectionStringBuilder(Admin) { UserID = db, Password = "Test_pass123" }.ConnectionString;
            default:
                return $"Data Source={Path.Combine(_dir, name + ".db")}";
        }
    }
}

[CollectionDefinition("platform")]
public class PlatformCollection : ICollectionFixture<TestPlatform>;

public static class TestUsers
{
    public static DevToken User(string id, params string[] roles) => new(id, $"Name {id}", $"{id}@example.test", roles, false);
    public static DevToken App(string id, params string[] roles) => new(id, id, null, roles.Length > 0 ? roles : [PlatformRoles.Service], true);

    public static HttpClient As<T>(this WebApplicationFactory<T> f, DevToken who) where T : class
    {
        var c = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(DevToken.Scheme, who.Encode());
        return c;
    }

    public static async Task<JsonElement> JsonAsync(this HttpClient c, string url)
    {
        var res = await c.GetAsync(url);
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.IsSuccessStatusCode, $"{url} -> {(int)res.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    public static Task<HttpResponseMessage> SendAsync(this HttpClient c, string url, object body) => c.PostAsJsonAsync(url, body, PlatformJson.Options);

    public static async Task<string?> CodeAsync(this HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.TryGetProperty("code", out var c) ? c.GetString() : null;

    public static async Task<HttpResponseMessage> UploadAsync(this HttpClient c, string name, byte[] content)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(content), "file", name } };
        return await c.PostAsync("/api/files", form);
    }

    public static async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> ok, int seconds = 25)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var value = await read();
            if (ok(value)) return value;
            Assert.True(DateTime.UtcNow < until, $"Condition not met in {seconds}s. Last value: {value}");
            await Task.Delay(300);
        }
    }
}
