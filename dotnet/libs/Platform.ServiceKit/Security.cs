using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Clients;

namespace Platform.ServiceKit;

public static class Policies
{
    /// <summary>A signed-in person (not a background application).</summary>
    public const string User = "platform-user";
    /// <summary>A portal or service calling with its own identity and the Platform.Service role.</summary>
    public const string Service = "platform-service";
    public const string Admin = "platform-admin";
    public const string Auditor = "platform-auditor";
    /// <summary>May look at the health of services, and nothing else.</summary>
    public const string Operator = "platform-operator";
}

public static class PlatformRoles
{
    public const string Service = "Platform.Service";
    public const string Admin = "Platform.Admin";
    public const string Auditor = "Platform.Auditor";
    public const string Operator = "Platform.Operator";
}

/// <summary>Who is calling. Inject it anywhere in a request.</summary>
public class CurrentUser(IHttpContextAccessor accessor, IConfiguration config)
{
    private ClaimsPrincipal P => accessor.HttpContext?.User ?? new ClaimsPrincipal();
    public string Id => P.FindFirstValue("oid") ?? throw new InvalidOperationException("No authenticated caller.");
    public string Name => P.FindFirstValue("name") ?? Id;
    public string? Email => P.FindFirstValue("email") ?? P.FindFirstValue("preferred_username");
    public bool IsApp => Security.IsApp(P);
    public string[] GetRoles() => P.FindAll("roles").Select(c => c.Value).ToArray();
    public bool IsInRole(string role) => P.HasClaim("roles", role);
    public PersonRef Person => new(Id, Name, Email);

    /// <summary>Calling application, taken from the token and never from the request body.</summary>
    public string Application
    {
        get
        {
            var id = P.FindFirstValue("azp") ?? P.FindFirstValue("appid") ?? "unknown";
            return config[$"Platform:Applications:{id}"] ?? id;
        }
    }
}

public static class Security
{
    // Entra puts "scp" in tokens issued for a person and leaves it out of app-only tokens.
    internal static bool IsApp(ClaimsPrincipal p) => p.Identity?.IsAuthenticated == true && !p.HasClaim(c => c.Type == "scp");

    internal static void AddPlatformSecurity(this IHostApplicationBuilder builder)
    {
        var config = builder.Configuration;
        var auth = builder.Services.AddAuthentication(o => o.DefaultScheme = "platform");

        switch (config["Auth:Mode"])
        {
            case "Dev" when builder.Environment.IsDevelopment():
                auth.AddScheme<AuthenticationSchemeOptions, DevAuthHandler>("platform", null);
                break;
            case "Dev":
                throw new InvalidOperationException("Auth:Mode=Dev is only allowed in the Development environment.");
            case "Entra":
                // https://login.microsoftonline.com/{tenant id}
                var authority = config["Auth:Authority"] ?? throw new InvalidOperationException("Missing setting Auth:Authority.");
                var audience = config["Auth:Audience"] ?? throw new InvalidOperationException("Missing setting Auth:Audience.");
                auth.AddJwtBearer("platform", o =>
                {
                    o.Authority = $"{authority.TrimEnd('/')}/v2.0";
                    o.MapInboundClaims = false;
                    // Entra uses either form depending on the app registration.
                    o.TokenValidationParameters.ValidAudiences =
                        [audience, audience.StartsWith("api://") ? audience["api://".Length..] : $"api://{audience}"];
                    o.TokenValidationParameters.NameClaimType = "name";
                    o.TokenValidationParameters.RoleClaimType = "roles";
                });
                break;
            default:
                throw new InvalidOperationException("Set Auth:Mode to Entra (or Dev for local development).");
        }

        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.User, p => p.RequireAuthenticatedUser().RequireAssertion(c => !IsApp(c.User)))
            .AddPolicy(Policies.Service, p => p.RequireAuthenticatedUser().RequireClaim("roles", PlatformRoles.Service).RequireAssertion(c => IsApp(c.User)))
            .AddPolicy(Policies.Admin, p => p.RequireAuthenticatedUser().RequireClaim("roles", PlatformRoles.Admin))
            .AddPolicy(Policies.Auditor, p => p.RequireAuthenticatedUser().RequireClaim("roles", PlatformRoles.Auditor))
            .AddPolicy(Policies.Operator, p => p.RequireAuthenticatedUser().RequireClaim("roles", PlatformRoles.Operator, PlatformRoles.Admin));
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<CurrentUser>();
    }
}

internal class DevAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(DevToken.Scheme + " ")) return Task.FromResult(AuthenticateResult.NoResult());
        if (DevToken.Decode(header[(DevToken.Scheme.Length + 1)..]) is not { } t) return Task.FromResult(AuthenticateResult.Fail("Bad dev token."));

        var claims = new List<Claim> { new("oid", t.Id), new("name", t.Name), new("azp", t.IsApp ? t.Id : "dev-web") };
        if (t.Email is not null) claims.Add(new("preferred_username", t.Email));
        if (!t.IsApp) claims.Add(new("scp", "access"));
        claims.AddRange(t.Roles.Select(r => new Claim("roles", r)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, "name", "roles"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
