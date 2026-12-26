using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jagveer.Platform.Runtime.Keys;
using Jagveer.Platform.Runtime.SignIn;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Application.Common;
using Xygnal.Application.Workspaces;
using static Xygnal.Tests.TestApp;

namespace Xygnal.Tests.Identity;

/// <summary>API keys and connected assistants.</summary>
public sealed class AgentTests
{
    private const string Keys = Studio + "/api-keys";
    private static readonly string Connector = "jgmcp_" + new string('A', 43);

    private static Task<HttpResponseMessage> DraftAsync(HttpClient client) => client.PostAsJsonAsync(Studio + "/actions", new { title = "Draft" });

    [PostgresFact]
    public async Task A_key_opens_only_what_its_permissions_name_until_it_is_revoked()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        var (key, token, id) = await app.CreateKeyAsync();
        using var _ = key;
        using var ada = app.SignIn();
        var listing = await ada.GetStringAsync(Keys);
        Assert.DoesNotContain(token, listing);
        Assert.DoesNotContain(SecretTokens.Hash(token), listing);
        var item = Assert.Single(JsonSerializer.Deserialize<JsonElement>(listing).GetProperty("items").EnumerateArray());
        Assert.Equal(90, (item.GetProperty("expiresAt").GetDateTimeOffset() - item.GetProperty("createdAt").GetDateTimeOffset()).Days);
        Assert.Equal("read", Assert.Single(item.GetProperty("scopes").EnumerateArray()).GetString());

        Assert.Equal(HttpStatusCode.OK, (await key.GetAsync(Studio + "/products")).StatusCode);
        // Claude shows only an icon that comes with the answer.
        Assert.Contains("\"icons\":[{\"src\":\"data:image/jpeg;base64,", await (await InitializeAsync(key)).Content.ReadAsStringAsync());
        await RefusedAsync(await DraftAsync(key), 403, "insufficient-scope");
        foreach (var person in new[] { "/api/workspaces", Keys, Studio + "/contacts", Studio + "/connections" })
            await RefusedAsync(await key.GetAsync(person), 403, "insufficient-scope");
        await RefusedAsync(await key.GetAsync("/api/workspaces/other/products"), 404, "not-found");

        Assert.Equal(HttpStatusCode.NoContent, (await ada.DeleteAsync(Keys + "/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await key.GetAsync(Studio + "/products")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await InitializeAsync(key)).StatusCode);
    }

    [PostgresFact]
    public async Task A_key_can_do_no_more_than_its_person_can_now()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        var (key, _, _) = await app.CreateKeyAsync("drafts");
        using var _ = key;
        // Allowed to draft: what's missing is the product it is about, and the idempotency key before that.
        await RefusedAsync(await DraftAsync(key), 400, "invalid-request");

        app.Accounts.Workspaces = [TestAccounts.Workspace("viewer")];
        app.ForgetAnswers();
        using var viewer = new HttpRequestMessage(HttpMethod.Post, Studio + "/actions") { Content = JsonContent.Create(new { title = "Draft" }) };
        viewer.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await key.SendAsync(viewer)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await key.GetAsync(Studio + "/products")).StatusCode);

        app.Accounts.Workspaces = [TestAccounts.Workspace(revision: 8, features: ["ai"])];
        app.ForgetAnswers();
        await RefusedAsync(await key.GetAsync(Studio + "/products"), 402, "feature-not-included");

        app.Accounts.Away = true;
        app.ForgetAnswers();
        await RefusedAsync(await key.GetAsync(Studio + "/products"), 503, "accounts-unavailable");

        app.Accounts.Away = false;
        app.Accounts.Workspaces = [];
        app.ForgetAnswers();
        await RefusedAsync(await key.GetAsync(Studio + "/products"), 404, "not-found");
    }

    [PostgresFact]
    public async Task Keys_can_be_switched_off_for_a_deployment_and_still_be_revoked()
    {
        await using var database = await TestDb.PostgresAsync();
        string token, id;
        await using (var before = new TestApp(database)) (_, token, id) = await before.CreateKeyAsync();
        await using var app = new TestApp(database, new() { ["Features:apiKeys"] = "false", ["Features:mcp"] = "false" });
        using var key = app.With(token);
        using var ada = app.SignIn();
        Assert.Equal(HttpStatusCode.Unauthorized, (await key.GetAsync(Studio + "/products")).StatusCode);
        await RefusedAsync(await ada.PostAsJsonAsync(Keys, new { name = "Another" }), 404, "feature-disabled");
        Assert.Equal(HttpStatusCode.NotFound, (await InitializeAsync(ada)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ada.GetAsync("/.well-known/oauth-protected-resource/mcp")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ada.DeleteAsync(Keys + "/" + id)).StatusCode);
        Assert.Equal("""{"items":[]}""", await ada.GetStringAsync(Keys));
    }

    [PostgresFact]
    public async Task Keys_expire_and_have_known_permissions()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        var (key, _, _) = await app.CreateKeyAsync();
        using var _ = key;
        using var ada = app.SignIn();
        foreach (var wrong in new object[] { new { name = "Long", expiresInDays = 366 }, new { name = "Extra", scopes = new[] { "approve" } }, new { name = " " } })
            await RefusedAsync(await ada.PostAsJsonAsync(Keys, wrong), 400, "invalid-request");
        await using var db = database.Open();
        await db.Set<ApiKey>().ExecuteUpdateAsync(set => set.SetProperty(k => k.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await key.GetAsync(Studio + "/products")).StatusCode);
    }

    [PostgresFact]
    public async Task An_assistant_that_was_connected_in_Accounts_uses_the_tools_it_was_allowed()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var anonymous = app.CreateClient();
        var metadata = await ReadAsync(await anonymous.GetAsync("/.well-known/oauth-protected-resource/mcp"));
        Assert.Equal("https://xygnal.example.org/mcp", metadata.GetProperty("resource").GetString());
        Assert.Equal(["xygnal.read", "xygnal.triage", "xygnal.drafts", "xygnal.outcomes"],
            metadata.GetProperty("scopes_supported").EnumerateArray().Select(s => s.GetString()));
        Assert.Contains("resource_metadata=", (await InitializeAsync(anonymous)).Headers.WwwAuthenticate.ToString());

        using var assistant = app.With(Connector);
        using var ada = app.SignIn();
        await ReadAsync(await ada.GetAsync("/api/workspaces"));
        // People use the app. The MCP server takes only keys and connected assistants.
        Assert.Equal(HttpStatusCode.Unauthorized, (await InitializeAsync(ada)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await InitializeAsync(assistant)).StatusCode);
        // The directories of ChatGPT and Claude refuse a tool that leaves out one of these.
        var listed = await (await McpAsync(assistant, "tools/list", new { })).Content.ReadAsStringAsync();
        using (var reply = JsonDocument.Parse(listed[listed.IndexOf('{')..]))
            Assert.All(reply.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray(), tool =>
            {
                Assert.All(["readOnlyHint", "destructiveHint", "openWorldHint"], hint =>
                    Assert.True(tool.GetProperty("annotations").GetProperty(hint).ValueKind is JsonValueKind.True or JsonValueKind.False));
                Assert.Equal("xygnal.read", tool.GetProperty("_meta").GetProperty("securitySchemes")[0].GetProperty("scopes")[0].GetString());
            });
        async Task<string> UseAsync(string name, object arguments)
        {
            var reply = await McpAsync(assistant, "tools/call", new { name, arguments });
            Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
            return await reply.Content.ReadAsStringAsync();
        }
        Assert.DoesNotContain("\"isError\":true", await UseAsync("list_products", new { }));
        // A refusal says which argument is wrong, so that the assistant can send the right one.
        Assert.Contains("does not have permission", await UseAsync("review_opportunity", new { }));
        var oversized = await McpAsync(assistant, "tools/call", new { name = "list_products", arguments = new { cursor = new string('a', 262145) } });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
        Assert.Contains("id: is required", await UseAsync("get_opportunity", new { }));
        Assert.Contains("does not have permission", await UseAsync("review_opportunity",
            new { id = Guid.NewGuid(), revision = 1, decision = "qualify", reason = "Fits", idempotencyKey = Guid.NewGuid() }));
        // Only /mcp takes them.
        await RefusedAsync(await assistant.GetAsync(Studio + "/products"), 403, "insufficient-scope");

        // Their role changed since they last opened the app. The assistant goes on, with what they may do now.
        app.Accounts.Workspaces = [TestAccounts.Workspace("viewer")];
        Assert.Equal(HttpStatusCode.OK, (await InitializeAsync(assistant)).StatusCode);
        await using (var db = database.Open()) Assert.Equal("Viewer", (await db.Memberships.SingleAsync()).Role);

        app.Accounts.Connection = "xygnal.read xygnal.approve";
        Assert.Equal(HttpStatusCode.Unauthorized, (await InitializeAsync(assistant)).StatusCode);
        app.Accounts.Away = true;
        await RefusedAsync(await InitializeAsync(assistant), 503, "accounts-unavailable");
    }

    [PostgresFact]
    public async Task An_assistant_works_for_somebody_who_never_opened_Xygnal()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var assistant = app.With(Connector);
        Assert.Equal(HttpStatusCode.OK, (await InitializeAsync(assistant)).StatusCode);
        // Their first visit says what they are called.
        using var ada = app.SignIn();
        await ReadAsync(await ada.GetAsync("/api/workspaces"));
        await using (var db = database.Open()) Assert.Equal("Ada", (await db.Accounts.SingleAsync()).Name);
    }

    [PostgresFact]
    public async Task A_key_listing_uses_each_owners_current_permission()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        await ReadAsync(await ada.GetAsync(Keys));
        app.Accounts.Workspaces = [TestAccounts.Workspace("viewer")];
        using var viewer = app.With(app.Accounts.Token("grace"));
        await ReadAsync(await viewer.GetAsync(Keys));
        await using var scope = app.Services.CreateAsyncScope();
        var actor = scope.ServiceProvider.GetRequiredService<Actor>();
        await scope.ServiceProvider.GetRequiredService<WorkspaceAccess>().FillAsync(actor, "ada", "studio", null, null, default);
        var rules = scope.ServiceProvider.GetRequiredService<IApiKeyRules>();
        var owner = await rules.FindAsync("grace", "studio", true, default);
        Assert.Equal(["read"], owner!.Scopes);
        Assert.Null(await rules.FindAsync("gone", "studio", true, default));
        Assert.True(actor.IsAdmin);
    }

    [PostgresFact]
    public async Task Viewers_make_keys_that_read_and_admins_see_whose_keys_there_are()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        await ReadAsync(await ada.PostAsJsonAsync(Keys, new { name = "Reports" }));
        Assert.Equal("Ada", (await ReadAsync(await ada.GetAsync(Keys))).GetProperty("items")[0].GetProperty("owner").GetString());

        app.Accounts.Workspaces = [TestAccounts.Workspace("viewer")];
        using var viewer = app.SignIn();
        await RefusedAsync(await viewer.PostAsJsonAsync(Keys, new { name = "Drafts", scopes = new[] { "read", "drafts" } }), 422, "scope-not-allowed");

        app.Accounts.Workspaces = [TestAccounts.Workspace(revision: 8, features: ["ai"])];
        using var downgraded = app.SignIn();
        await RefusedAsync(await downgraded.PostAsJsonAsync(Keys, new { name = "After a downgrade" }), 402, "feature-not-included");
        Assert.Single((await ReadAsync(await downgraded.GetAsync(Keys))).GetProperty("items").EnumerateArray());
    }
}
