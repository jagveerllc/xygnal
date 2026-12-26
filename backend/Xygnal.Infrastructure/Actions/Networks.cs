using System.Net;
using System.Text.Json;
using Jagveer.Platform.Runtime.OutsideAccounts;
using Jagveer.Platform.Runtime.Outbound;
using Microsoft.Extensions.Options;
using Xygnal.Application.Actions;

namespace Xygnal.Infrastructure.Actions;

/// <summary>A network where people connect their account by signing in. Someone who leaves out a permission can't connect it.</summary>
public abstract class Network(OutboundHttp http, TimeProvider clock, IOptions<DeliveryOptions> delivery) : OAuthProvider(http, clock)
{
    protected override string? ClientId => delivery.Value.SignIn(Id)?.ClientId;
    protected override string? ClientSecret => delivery.Value.SignIn(Id)?.ClientSecret;

    public override async Task<OAuthTokens> ExchangeAsync(string code, string callback, string verifier, CancellationToken ct)
    {
        var tokens = await base.ExchangeAsync(code, callback, verifier, ct);
        char[] between = [' ', ','];
        return tokens.Scopes is { } given && Scopes!.Split(between).Except(given.Split(between)).Any()
            ? throw new OAuthRefusedException($"{Name} gave fewer permissions.")
            : tokens;
    }

    /// <summary>Reads something from the network's API with someone's token.</summary>
    protected async Task<JsonElement> GetAsync(string url, string? token, CancellationToken ct)
    {
        var headers = token is null ? [] : new[] { KeyValuePair.Create("Authorization", "Bearer " + token) };
        var response = await Http.SendAsync(new OutboundRequest(url) { Headers = headers }, ct);
        if (!response.IsSuccess)
            throw new OAuthRefusedException($"{Name} answered {(int)response.Status}.", response.Status == HttpStatusCode.Unauthorized);
        try
        {
            var answer = JsonSerializer.Deserialize<JsonElement>(response.Body);
            if (answer.ValueKind == JsonValueKind.Object) return answer;
        }
        catch (JsonException) { }
        throw new OAuthRefusedException($"{Name} gave no answer that can be read.");
    }
}

/// <summary>Its tokens last two hours, and are renewed with a token that works once.</summary>
public sealed class X(OutboundHttp http, TimeProvider clock, IOptions<DeliveryOptions> delivery) : Network(http, clock, delivery)
{
    public override string Id => Channel.X;
    public override string Name => "X";
    protected override string AuthorizeUrl => "https://x.com/i/oauth2/authorize";
    protected override string TokenUrl => "https://api.x.com/2/oauth2/token";
    protected override string RevokeUrl => "https://api.x.com/2/oauth2/revoke";
    protected override string Scopes => "users.read tweet.read tweet.write offline.access";
    protected override bool UsesBasicAuthentication => true;

    public override async Task<OutsideProfile> DescribeAsync(OAuthTokens tokens, CancellationToken ct) =>
        (await GetAsync("https://api.x.com/2/users/me", tokens.AccessToken, ct)).TryGetProperty("data", out var person) &&
        Text(person, "id") is { } id && Text(person, "username") is { } name
            ? new(id, "@" + name)
            : throw new OAuthRefusedException("X didn't say whose account it is.");
}

/// <summary>Its tokens last 60 days. Only some of its partners can renew them, so people sign in again.</summary>
public sealed class LinkedIn(OutboundHttp http, TimeProvider clock, IOptions<DeliveryOptions> delivery) : Network(http, clock, delivery)
{
    public override string Id => Channel.LinkedIn;
    public override string Name => "LinkedIn";
    protected override string AuthorizeUrl => "https://www.linkedin.com/oauth/v2/authorization";
    protected override string TokenUrl => "https://www.linkedin.com/oauth/v2/accessToken";
    protected override string Scopes => "openid profile w_member_social";
    protected override bool UsesPkce => false;

    public override async Task<OutsideProfile> DescribeAsync(OAuthTokens tokens, CancellationToken ct)
    {
        var person = await GetAsync("https://api.linkedin.com/v2/userinfo", tokens.AccessToken, ct);
        return Text(person, "sub") is { } id && Text(person, "name") is { } name
            ? new("urn:li:person:" + id, name)
            : throw new OAuthRefusedException("LinkedIn didn't say whose account it is.");
    }
}

/// <summary>
/// A sign-in gives a token for an hour, which can be changed for one that lasts 60 days and renews itself while it works.
/// </summary>
public sealed class Instagram(OutboundHttp http, TimeProvider clock, IOptions<DeliveryOptions> delivery) : Network(http, clock, delivery)
{
    private const string Api = "https://graph.instagram.com/";

    public override string Id => Channel.Instagram;
    public override string Name => "Instagram";
    protected override string AuthorizeUrl => "https://www.instagram.com/oauth/authorize";
    protected override string TokenUrl => "https://api.instagram.com/oauth/access_token";
    protected override string Scopes => "instagram_business_basic,instagram_business_content_publish";
    protected override IEnumerable<KeyValuePair<string, string>> AuthorizeParameters => [new("enable_fb_login", "0")];
    protected override bool UsesPkce => false;

    protected override OAuthTokens Read(JsonElement answer) => base.Read(answer) with
    {
        Scopes = !answer.TryGetProperty("permissions", out var given) ? null
            : given.ValueKind == JsonValueKind.Array ? string.Join(',', given.EnumerateArray()) : given.ToString()
    };

    public override async Task<OAuthTokens> ExchangeAsync(string code, string callback, string verifier, CancellationToken ct)
    {
        var brief = await base.ExchangeAsync(code, callback, verifier, ct);
        return await LongAsync($"access_token?grant_type=ig_exchange_token&client_secret={Uri.EscapeDataString(ClientSecret!)}", brief.AccessToken,
            brief.Scopes, ct);
    }

    public override Task<OAuthTokens> RefreshAsync(string refreshToken, CancellationToken ct) =>
        LongAsync("refresh_access_token?grant_type=ig_refresh_token", refreshToken, null, ct);

    private async Task<OAuthTokens> LongAsync(string path, string token, string? scopes, CancellationToken ct)
    {
        var tokens = base.Read(await GetAsync($"{Api}{path}&access_token={Uri.EscapeDataString(token)}", null, ct));
        // A token that has ended can't be renewed, so half of its time is all that is counted on.
        var half = tokens.ExpiresAt is { } end ? (end - Clock.GetUtcNow()) / 2 : TimeSpan.FromDays(30);
        return tokens with { RefreshToken = tokens.AccessToken, ExpiresAt = Clock.GetUtcNow() + half, Scopes = scopes };
    }

    public override async Task<OutsideProfile> DescribeAsync(OAuthTokens tokens, CancellationToken ct)
    {
        var person = await GetAsync(Api + "me?fields=user_id,username,account_type", tokens.AccessToken, ct);
        return Text(person, "account_type") is "BUSINESS" or "CREATOR" or "MEDIA_CREATOR" &&
            person.TryGetProperty("user_id", out var userId) && userId.ToString() is { Length: > 0 and <= 32 } id && id.All(char.IsAsciiDigit) &&
            Text(person, "username") is { } name
                ? new(id, "@" + name)
                : throw new OAuthRefusedException("Instagram has no professional account for this sign-in.");
    }
}
