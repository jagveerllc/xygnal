using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Xygnal.Tests;

/// <summary>
/// Accounts and its sign-in, in memory, for one person with the sub <c>ada</c>. What a test sets here is in the next token
/// and in the answers of the service API. It also knows <c>ben</c>, a member of the first workspace.
/// </summary>
internal sealed class TestAccounts : HttpMessageHandler
{
    private const string Issuer = "https://login.example.org/realms/example";
    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "one" };

    public static readonly Dictionary<string, string?> Settings = new()
    {
        ["App:PublicUrl"] = "https://xygnal.example.org",
        ["Accounts:Url"] = "https://account.example.org",
        ["Accounts:ApiUrl"] = "http://accounts-api:8080",
        ["Accounts:Issuer"] = Issuer,
        ["Accounts:ClientSecret"] = "test-only"
    };

    /// <summary>The person's workspaces, as <see cref="Workspace"/> writes them.</summary>
    public List<object> Workspaces { get; set; } = [Workspace()];

    /// <summary>What a connected assistant may do. Null: there is no such connection.</summary>
    public string? Connection { get; set; } = "xygnal.read xygnal.drafts offline_access";

    /// <summary>What the person bought in the marketplace. Null: it doesn't answer.</summary>
    public bool? Purchased { get; set; } = true;

    /// <summary>The emails it was asked to send.</summary>
    public List<JsonElement> Emails { get; } = [];

    /// <summary>The service API doesn't answer.</summary>
    public bool Away { get; set; }

    public static object Workspace(string role = "admin", int revision = 7, string id = "ws_team", string slug = "studio", string kind = "team",
        string[]? features = null, Dictionary<string, int>? limits = null, bool included = true, string product = "xygnal") => new
    {
        id, slug, name = "Studio", kind, role, v = revision,
        products = included ? new Dictionary<string, object>
        {
            [product] = new
            {
                tier = "team", features = features ?? ["agents", "ai"], unlimited = new[] { "contacts", "events" },
                limits = limits ?? new() { ["products"] = 20, ["sources"] = 100, ["messages"] = 500, ["members"] = 10, ["source_interval_hours"] = 3 }
            }
        } : []
    };

    /// <summary>An access token with the person's workspaces. Null removes a claim.</summary>
    public string Token(string sub = "ada", DateTimeOffset? issuedAt = null, string client = "xygnal", Dictionary<string, object?>? claims = null)
    {
        var all = new Dictionary<string, object?>
        {
            ["sub"] = sub, ["typ"] = "Bearer", ["azp"] = client, ["name"] = "Ada", ["workspaces"] = JsonSerializer.SerializeToElement(Workspaces)
        };
        foreach (var (name, value) in claims ?? []) all[name] = value;
        var at = (issuedAt ?? DateTimeOffset.UtcNow).UtcDateTime;
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = client, IssuedAt = at, NotBefore = at, Expires = at.AddMinutes(5),
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256),
            Claims = all.Where(claim => claim.Value != null).ToDictionary(claim => claim.Key, claim => claim.Value!)
        });
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        switch (request.RequestUri!.AbsolutePath)
        {
            case "/realms/example/.well-known/openid-configuration":
                return Ok(new { issuer = Issuer, jwks_uri = Issuer + "/certs", token_endpoint = Issuer + "/token" });
            case "/realms/example/certs":
                var key = SigningKey.Rsa.ExportParameters(false);
                return Ok(new
                {
                    keys = new[]
                    {
                        new
                        {
                            kty = "RSA", use = "sig", alg = "RS256", kid = SigningKey.KeyId,
                            n = Base64UrlEncoder.Encode(key.Modulus), e = Base64UrlEncoder.Encode(key.Exponent)
                        }
                    }
                });
            case "/realms/example/token":
                return Ok(new { access_token = "service", expires_in = 300, token_type = "Bearer" });
        }

        Assert.Equal("Bearer service", request.Headers.Authorization?.ToString());
        if (Away) return new(HttpStatusCode.ServiceUnavailable);
        var question = request.Content == null ? default : await request.Content.ReadFromJsonAsync<JsonElement>(ct);
        switch (request.RequestUri.AbsolutePath)
        {
            case "/v1/accounts/ada/workspaces":
                return Ok(new { sub = "ada", workspaces = Workspaces });
            case "/v1/accounts/ben/workspaces":
                return Ok(new { sub = "ben", workspaces = new[] { Workspace("member") } });
            case "/v1/bug-reports":
                return Ok(new { open = false });
            case "/v1/oauth/introspect":
                var resource = question.GetProperty("resource").GetString();
                return Connection == null ? Ok(new { active = false }) : Ok(new
                {
                    active = true, sub = "ada", aud = resource, scope = Connection, workspace = Workspaces[0], client_id = "assistant",
                    connection_id = "connection-1", exp = DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds()
                });
            case "/v1/emails":
                Emails.Add(question);
                return Ok(new { status = "queued" });
            case "/v1/commerce/access":
                Assert.Equal("field-research", question.GetProperty("resource").GetString());
                return Purchased is { } granted ? Ok(new { granted }) : new(HttpStatusCode.InternalServerError);
            default:
                throw new InvalidOperationException("Accounts has no answer for " + request.RequestUri);
        }
    }

    private static HttpResponseMessage Ok(object reply) => new(HttpStatusCode.OK) { Content = JsonContent.Create(reply) };
}
