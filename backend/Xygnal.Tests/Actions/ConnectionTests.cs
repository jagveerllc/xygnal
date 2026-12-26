using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jagveer.Platform.Runtime.OutsideAccounts;
using Jagveer.Platform.Runtime.SignIn;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xygnal.Application.Actions;
using Xygnal.Application.Products;
using Xygnal.Domain.Identity;
using Xygnal.Infrastructure.Actions;

namespace Xygnal.Tests.Actions;

/// <summary>Accounts at X, LinkedIn, Instagram and Caxadia: connecting, renewing and disconnecting.</summary>
public sealed class ConnectionTests
{
    private readonly FakeClock clock = new() { Value = new(2026, 1, 5, 13, 0, 0, TimeSpan.Zero) };
    private readonly Actor actor = TestDb.Owner();
    private readonly Services services = new();
    private readonly Product product;

    public ConnectionTests() => product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Example Arcade" };

    private async Task<XygnalHandlers> StartAsync(XygnalDbContext db)
    {
        db.AddRange(new Workspace { Id = actor.WorkspaceId, ExternalId = "ws_personal" }, product);
        await db.SaveChangesAsync();
        var client = new SignInDeliveryOptions
            { Enabled = true, CostApproved = true, AdvancedAccess = true, ClientId = "app", ClientSecret = "server-side-secret" };
        return new(db, new TestAuthority(actor), clock, s => s.AddSingleton<IHttpClientFactory>(services).AddSingleton(Options.Create(new DeliveryOptions
        {
            Enabled = true, X = client, LinkedIn = client, Instagram = client,
            Caxadia = { Enabled = true, Origin = "https://caxadia.example.org" }
        })));
    }

    /// <summary>Goes to the provider and comes back with <paramref name="code"/>. Answers the page that opens.</summary>
    private async Task<string> SignInAsync(XygnalHandlers app, string channel, string code = "code", Action<Uri>? look = null)
    {
        var target = new StartLogin(product.Id, channel, clock.Value.AddDays(30), true);
        var provider = await app.Send(new StartProviderLoginCommand(actor, target));
        var login = new ProviderLogin(actor.WorkspaceId, actor.UserId, target);
        var ticket = app.Service<OutsideSignIn>().Start(new DefaultHttpContext(), channel, "https://xygnal.example.org/back", login);
        look?.Invoke(new Uri(provider.SignInUrl(ProviderLogin.Callback(new("xygnal", "https://xygnal.example.org"), channel), ticket)));
        return await app.Send(new CompleteProviderLoginCommand(new(login, code.Length == 0 ? null : code, ticket.Verifier)));
    }

    private async Task<ActionView> ReviewAsync(XygnalHandlers app, ConnectionView account, string audience = "public")
    {
        var draft = await app.Send(new SaveActionCommand(actor, null,
            new ActionDraft(product.Id, "Share launch", "New demo", account.Channel, ConnectionId: account.Id, Audience: audience)));
        return await app.Send(new DecideActionCommand(actor, draft.Id, "submit", new(draft.Revision)));
    }

    private async Task ApproveAsync(XygnalHandlers app, ActionView action)
    {
        var preview = await app.Send(new PreviewActionCommand(actor, action.Id, action.Revision));
        await app.Send(new DecideActionCommand(actor, action.Id, "approve", new(action.Revision, PreviewToken: preview.PreviewToken)));
    }

    private async Task<ConnectionView> AccountAsync(XygnalHandlers app) => Assert.Single((await app.Send(new ListConnectionsQuery(actor))).Items);

    [Theory]
    [InlineData("x", "x.com", "555", "@builder")]
    [InlineData("instagram", "www.instagram.com", "123", "@builder")]
    [InlineData("linkedin", "www.linkedin.com", "urn:li:person:123", "Builder")]
    public async Task An_admin_connects_an_account_by_signing_in(string channel, string host, string id, string name)
    {
        using var db = TestDb.Create();
        using var app = await StartAsync(db);
        // A key can't stand in for the sign-in.
        Assert.Equal(403, await app.Refused(new ConnectAccountCommand(actor,
            new(product.Id, channel, "a-users-token", clock.Value.AddDays(5), CanPublish: true))));
        Assert.EndsWith("&login=canceled", await SignInAsync(app, channel, code: ""));
        services.Permissions = "openid";
        Assert.EndsWith("&login=failed", await SignInAsync(app, channel));
        services.Permissions = null;
        Assert.Empty(db.ChannelGrants);

        var page = await SignInAsync(app, channel, look: url =>
        {
            Assert.Equal(host, url.Host);
            Assert.DoesNotContain("server-side-secret", url.Query);
            var query = QueryHelpers.ParseQuery(url.Query);
            Assert.Equal("https://xygnal.example.org/api/delivery/oauth/" + channel, query["redirect_uri"].ToString());
            Assert.Equal(channel == "x" ? "S256" : null, query.GetValueOrDefault("code_challenge_method").ToString() is { Length: > 0 } way ? way : null);
        });
        Assert.EndsWith("&login=connected", page);
        var grant = await db.ChannelGrants.SingleAsync();
        Assert.Equal((id, name, actor.UserId, clock.Value.AddDays(30)), (grant.ProviderId, grant.Author, grant.CreatedBy, grant.ExpiresAt));
        var account = await AccountAsync(app);
        Assert.Equal((true, false), (account.CanPublish, account.ConnectAgain));
        // Instagram's first token is changed for a longer one, of which only half the time is counted on.
        Assert.Equal(channel == "instagram" ? 1 : 2, ((await db.OutsideAccounts.SingleAsync()).ExpiresAt!.Value - clock.Value).TotalHours);

        actor.Role = "Viewer";
        Assert.Equal(403, await XygnalHandlers.RefusedAsync(() => app.Send(new CompleteProviderLoginCommand(
            new(new(actor.WorkspaceId, actor.UserId, new(product.Id, channel, clock.Value.AddDays(5), true)), "code", "verifier")))));
    }

    [PostgresFact]
    public async Task A_sign_in_renews_itself_and_is_given_back_at_the_end()
    {
        await using var pg = await TestDb.PostgresAsync();
        await using var db = pg.Open();
        using var app = await StartAsync(db);
        var worker = app.Create<Dispatcher>();
        await SignInAsync(app, "x");
        clock.Value = clock.Value.AddHours(3);
        var account = await AccountAsync(app);
        await ApproveAsync(app, await ReviewAsync(app, account));
        Assert.True(await worker.RunOnceAsync(default));
        Assert.Equal("published", (await db.WorkItems.SingleAsync()).Status);
        Assert.Equal("Bearer token-2", services.Used);

        var next = await ReviewAsync(app, account);
        await ApproveAsync(app, next);
        await app.Send(new DisconnectAccountCommand(actor, account.Id));
        Assert.False(await worker.RunOnceAsync(default));
        Assert.Equal("canceled", (await db.WorkItems.SingleAsync(w => w.Id == next.Id)).Status);
        Assert.Equal(1, (await db.MessageCounters.SingleAsync()).Count);
        Assert.Contains("renew-2", services.GivenBack);
        Assert.Empty(await db.OutsideAccounts.ToListAsync());
        Assert.Empty((await app.Send(new ListConnectionsQuery(actor))).Items);
    }

    [PostgresFact]
    public async Task A_refused_key_asks_for_a_new_one_and_keeps_its_drafts()
    {
        await using var pg = await TestDb.PostgresAsync();
        await using var db = pg.Open();
        using var app = await StartAsync(db);
        var key = new GrantInput(product.Id, "caxadia", SecretTokens.Create("caxk_"), clock.Value.AddDays(5), CanPublish: true);
        await app.Send(new ConnectAccountCommand(actor, key));
        var account = await AccountAsync(app);
        var action = await ReviewAsync(app, account, "instance");
        services.Refuses = true;
        Assert.Equal(409, await app.Refused(new PreviewActionCommand(actor, action.Id, action.Revision)));
        Assert.Equal((false, true), ((await AccountAsync(app)).CanPublish, (await AccountAsync(app)).ConnectAgain));
        Assert.Equal(409, await app.Refused(new ConnectAccountCommand(actor, key)));

        services.Refuses = false;
        db.ChangeTracker.Clear();
        await app.Send(new ConnectAccountCommand(actor, key with { ExpiresAt = clock.Value.AddDays(9) }));
        var again = await AccountAsync(app);
        Assert.Equal((account.Id, true, false), (again.Id, again.CanPublish, again.ConnectAgain));
        await app.Send(new PreviewActionCommand(actor, action.Id, action.Revision));

        await app.Send(new DeleteProductCommand(actor, product.Id, product.Revision));
        Assert.Empty(await db.OutsideAccounts.AsNoTracking().ToListAsync());
    }

    private sealed class Services : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Guid workspace = Guid.NewGuid();
        private int tokens;

        public string? Permissions, Used, GivenBack;
        public bool Refuses;

        public HttpClient CreateClient(string name) => new(this, false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Refuses) return new(HttpStatusCode.Unauthorized);
            Used = request.Headers.Authorization?.ToString();
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/2/oauth2/token" or "/oauth/access_token" or "/oauth/v2/accessToken" or "/access_token":
                    tokens++;
                    return Json(new { access_token = "token-" + tokens, refresh_token = "renew-" + tokens, expires_in = 7200, scope = Permissions, permissions = Permissions });
                case "/2/oauth2/revoke":
                    GivenBack = await request.Content!.ReadAsStringAsync(ct);
                    return Json(new { revoked = true });
                case "/api/workspaces":
                    return Json(new[] { new { id = workspace, externalId = "ws_personal", slug = "builder", kind = "Team", role = "Owner",
                        canPublish = true, canPublishPosts = true, entitlements = new { included = true } } });
                case "/2/users/me": return Json(new { data = new { id = "555", username = "builder" } });
                case "/v2/userinfo": return Json(new { sub = "123", name = "Builder" });
                case "/me": return Json(new { user_id = "123", account_type = "BUSINESS", username = "builder" });
                case "/2/tweets": return Json(new { data = new { id = "222" } });
                default: return new(HttpStatusCode.NotFound);
            }
        }

        private static readonly JsonSerializerOptions Present = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

        private static HttpResponseMessage Json(object result) => new(HttpStatusCode.OK) { Content = JsonContent.Create(result, options: Present) };
    }
}
