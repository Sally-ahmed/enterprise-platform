using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Identity.Client;

namespace Platform.Clients;

public static class PlatformJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };
}

public class AuditClient(HttpClient http)
{
    public Task WriteAsync(AuditEventDto e, CancellationToken ct = default) =>
        http.SendJsonAsync(HttpMethod.Post, "api/audit-events", e, ct);
}

public class NotificationsClient(HttpClient http)
{
    public Task SendAsync(SendNotification n, CancellationToken ct = default) =>
        http.SendJsonAsync(HttpMethod.Post, "api/notifications", n, ct);
}

public class ApprovalsClient(HttpClient http)
{
    public Task SubmitAsync(SubmitApproval a, CancellationToken ct = default) =>
        http.SendJsonAsync(HttpMethod.Post, "api/requests", a, ct);

    public async Task<ApprovalDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        using var res = await http.GetAsync($"api/requests/{id}", ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        await res.EnsureOkAsync(ct);
        return await res.Content.ReadFromJsonAsync<ApprovalDto>(PlatformJson.Options, ct);
    }

    public async Task<List<ApprovalStatusDto>> GetStatusesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        using var res = await http.SendJsonAsync(HttpMethod.Post, "api/requests/status-query", ids, ct);
        return await res.Content.ReadFromJsonAsync<List<ApprovalStatusDto>>(PlatformJson.Options, ct) ?? [];
    }
}

public class FilesClient(HttpClient http)
{
    /// <summary>Claims an uploaded file for this application. Fails unless <paramref name="ownerId"/> uploaded it.</summary>
    public async Task<FileInfoDto> LinkAsync(Guid id, string ownerId, string reference, CancellationToken ct = default)
    {
        using var res = await http.SendJsonAsync(HttpMethod.Post, $"api/files/{id}/link", new LinkFile(ownerId, reference), ct);
        return (await res.Content.ReadFromJsonAsync<FileInfoDto>(PlatformJson.Options, ct))!;
    }

    public async Task<Stream> OpenAsync(Guid id, CancellationToken ct = default)
    {
        var res = await http.GetAsync($"api/files/{id}/content", HttpCompletionOption.ResponseHeadersRead, ct);
        await res.EnsureOkAsync(ct);
        return await res.Content.ReadAsStreamAsync(ct);
    }
}

public class PlatformCallException(HttpStatusCode status, string body)
    : Exception($"Platform service returned {(int)status}: {body}")
{
    public HttpStatusCode Status { get; } = status;
}

internal static class HttpExtensions
{
    public static async Task<HttpResponseMessage> SendJsonAsync<T>(
        this HttpClient http, HttpMethod method, string url, T body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, options: PlatformJson.Options) };
        var res = await http.SendAsync(req, ct);
        await res.EnsureOkAsync(ct);
        return res;
    }

    public static async Task EnsureOkAsync(this HttpResponseMessage res, CancellationToken ct)
    {
        if (res.IsSuccessStatusCode) return;
        var body = await res.Content.ReadAsStringAsync(ct);
        throw new PlatformCallException(res.StatusCode, body.Length > 1000 ? body[..1000] : body);
    }
}

/// <summary>Adds this application's own token (client credentials) to calls to the shared services.</summary>
internal sealed class AppTokenHandler : DelegatingHandler
{
    private readonly IConfidentialClientApplication? _app;
    private readonly string _scope = "";
    private readonly string? _devHeader;

    public AppTokenHandler(IConfiguration config, IHostEnvironment env)
    {
        if (string.Equals(config["Auth:Mode"], "Dev", StringComparison.OrdinalIgnoreCase))
        {
            if (!env.IsDevelopment()) throw new InvalidOperationException("Auth:Mode=Dev is only allowed in the Development environment.");
            _devHeader = DevToken.ForApp(config["Platform:Application"] ?? env.ApplicationName);
            return;
        }
        string Required(string key) => config[key] ?? throw new InvalidOperationException($"Missing setting {key}.");
        _scope = Required("Platform:Scope");
        _app = ConfidentialClientApplicationBuilder.Create(Required("Auth:ClientId"))
            .WithClientSecret(Required("Auth:ClientSecret"))
            .WithAuthority(Required("Auth:Authority"))
            .Build();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = _devHeader is not null
            ? new AuthenticationHeaderValue(DevToken.Scheme, _devHeader)
            // MSAL caches the token and renews it before it expires.
            : new AuthenticationHeaderValue("Bearer", (await _app!.AcquireTokenForClient([_scope]).ExecuteAsync(cancellationToken)).AccessToken);
        return await base.SendAsync(request, cancellationToken);
    }
}

/// <summary>Unsigned identity for local development and tests only. Services refuse it outside Development.</summary>
public record DevToken(string Id, string Name, string? Email, string[] Roles, bool IsApp)
{
    public const string Scheme = "Dev";
    public string Encode() => Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this, PlatformJson.Options)));
    public static DevToken? Decode(string value)
    {
        try { return JsonSerializer.Deserialize<DevToken>(Convert.FromBase64String(value), PlatformJson.Options); }
        catch (Exception e) when (e is FormatException or JsonException) { return null; }
    }
    public static string ForApp(string app) => new DevToken(app, app, null, ["Platform.Service"], true).Encode();
}

public static class PlatformClientExtensions
{
    /// <summary>Sends this application's own token with every call. Use only for addresses of the shared services.</summary>
    public static IHttpClientBuilder AddPlatformToken(this IHttpClientBuilder client)
    {
        client.Services.TryAddTransient<AppTokenHandler>();
        return client.AddHttpMessageHandler<AppTokenHandler>();
    }

    /// <summary>Registers typed clients. Base addresses come from Platform:Services:{Audit|Notifications|Files|Approvals}.</summary>
    public static IServiceCollection AddPlatformClients(this IServiceCollection services, IConfiguration config)
    {
        Add<AuditClient>("Audit");
        Add<NotificationsClient>("Notifications");
        Add<FilesClient>("Files");
        Add<ApprovalsClient>("Approvals");
        return services;

        void Add<T>(string name) where T : class
        {
            services.AddHttpClient<T>(c =>
            {
                var url = config[$"Platform:Services:{name}"]
                    ?? throw new InvalidOperationException($"Missing setting Platform:Services:{name}.");
                c.BaseAddress = new Uri($"{url.TrimEnd('/')}/");
            })
            .AddPlatformToken()
            .AddStandardResilienceHandler();
        }
    }
}
