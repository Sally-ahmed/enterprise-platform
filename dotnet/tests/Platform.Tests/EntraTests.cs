using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Tests;

/// <summary>Checks the production sign-in path with tokens shaped like Entra's, signed by a key made for the test.</summary>
[Collection("platform")]
public class EntraTests(TestPlatform p)
{
    private const string Issuer = "https://login.example.test/tenant/v2.0";
    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "k1" };

    private async Task<HttpStatusCode> CallAsync(Dictionary<string, object> claims, string audience = "platform", SecurityKey? key = null, int expiresIn = 60)
    {
        await using var app = p.Audit.WithWebHostBuilder(b =>
        {
            b.UseSetting("Auth:Mode", "Entra");
            b.UseSetting("Auth:Authority", "https://login.example.test/tenant");
            b.UseSetting("Auth:Audience", "api://platform");
            b.ConfigureTestServices(s => s.PostConfigure<JwtBearerOptions>("platform", o =>
            {
                var config = new OpenIdConnectConfiguration { Issuer = Issuer };
                config.SigningKeys.Add(Key);
                o.ConfigurationManager = new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<OpenIdConnectConfiguration>(config);
            }));
        });
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = audience, Claims = claims,
            NotBefore = DateTime.UtcNow.AddHours(-2), IssuedAt = DateTime.UtcNow.AddHours(-2), Expires = DateTime.UtcNow.AddMinutes(expiresIn),
            SigningCredentials = new SigningCredentials(key ?? Key, SecurityAlgorithms.RsaSha256),
        });
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await client.GetAsync("/api/audit-events")).StatusCode;
    }

    private static Dictionary<string, object> Person(params string[] roles) =>
        new() { ["oid"] = "u1", ["name"] = "Sara", ["scp"] = "access", ["roles"] = roles };

    [Fact]
    public async Task Auditor_token_is_accepted() => Assert.Equal(HttpStatusCode.OK, await CallAsync(Person("Platform.Auditor")));

    [Fact]
    public async Task Missing_role_is_forbidden() => Assert.Equal(HttpStatusCode.Forbidden, await CallAsync(Person("Other")));

    [Fact]
    public async Task Token_for_another_application_is_refused() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(Person("Platform.Auditor"), audience: "some-other-app"));

    [Fact]
    public async Task Token_signed_by_someone_else_is_refused() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(Person("Platform.Auditor"), key: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "k1" }));

    [Fact]
    public async Task Expired_token_is_refused() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(Person("Platform.Auditor"), expiresIn: -30));
}
