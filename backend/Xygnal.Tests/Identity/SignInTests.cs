using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Application.Workspaces;
using static Xygnal.Tests.TestApp;

namespace Xygnal.Tests.Identity;

/// <summary>What the app keeps of what Accounts says about a person and their workspaces.</summary>
public sealed class SignInTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static async Task<JsonElement[]> WorkspacesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement[]>("/api/workspaces"))!;

    [PostgresFact]
    public async Task Everything_the_page_frame_needs_about_a_workspace_comes_from_the_token()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        app.Accounts.Workspaces =
        [
            TestAccounts.Workspace(), TestAccounts.Workspace(id: "ws_other", slug: "other", included: false),
            TestAccounts.Workspace("owner", id: "ws_ada", slug: "ada", kind: "personal")
        ];
        using var ada = app.SignIn();
        var found = await WorkspacesAsync(ada);
        Assert.Equal(["ada Personal Owner True", "other Team Admin False", "studio Team Admin True"], found.Select(w =>
            $"{w.GetProperty("slug")} {w.GetProperty("kind")} {w.GetProperty("role")} {w.GetProperty("entitlements").GetProperty("included")}").Order());
        Assert.Equal("ada", found[0].GetProperty("slug").GetString());
        var limits = found[0].GetProperty("entitlements").GetProperty("limits");
        Assert.Equal((20, JsonValueKind.Null), (limits.GetProperty("products").GetInt32(), limits.GetProperty("events").ValueKind));

        Assert.Equal(HttpStatusCode.OK, (await ada.GetAsync(Studio + "/products")).StatusCode);
        await RefusedAsync(await ada.GetAsync("/api/workspaces/other/products"), 403, "product-not-included");
        await RefusedAsync(await ada.GetAsync("/api/workspaces/another-team/products"), 404, "not-found");
    }

    [PostgresFact]
    public async Task Only_the_newest_answer_counts()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        var asAdmin = app.Accounts.Token(issuedAt: Now.AddMinutes(-2));
        app.Accounts.Workspaces = [TestAccounts.Workspace("viewer", revision: 8, slug: "renamed")];
        var asViewer = app.Accounts.Token(issuedAt: Now.AddMinutes(-1));
        app.Accounts.Workspaces = [];
        var removed = app.Accounts.Token(issuedAt: Now);

        async Task<string[]> SeenByAsync(string token)
        {
            using var client = app.With(token);
            return [.. (await WorkspacesAsync(client)).Select(w => $"{w.GetProperty("slug")} {w.GetProperty("role")}")];
        }
        Assert.Equal(["studio Admin"], await SeenByAsync(asAdmin));
        Assert.Equal(["renamed Viewer"], await SeenByAsync(asViewer));
        Assert.Equal(["renamed Viewer"], await SeenByAsync(asAdmin));
        await using (var db = database.Open())
        {
            var member = await db.Memberships.SingleAsync();
            foreach (var shared in new[] { true, false })
                db.Views.Add(new() { WorkspaceId = member.WorkspaceId, UserId = member.UserId, Name = $"Saved {shared}", Shared = shared });
            await db.SaveChangesAsync();
        }
        Assert.Empty(await SeenByAsync(removed));
        await using (var db = database.Open())
            Assert.True(Assert.Single(await db.Views.ToListAsync()).Shared);
        Assert.Empty(await SeenByAsync(asViewer));

        // Somebody else's older token doesn't undo what the Team is called now, and has their own role.
        app.Accounts.Workspaces = [TestAccounts.Workspace("member")];
        Assert.Equal(["renamed Member"], await SeenByAsync(app.Accounts.Token("grace", Now.AddMinutes(-2))));
    }

    [PostgresFact]
    public async Task The_same_list_in_a_newer_token_still_beats_an_older_one()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var first = app.With(app.Accounts.Token(issuedAt: Now.AddMinutes(-3)));
        await WorkspacesAsync(first);
        using var newest = app.With(app.Accounts.Token(issuedAt: Now, claims: new() { ["name"] = "Ada L." }));
        await WorkspacesAsync(newest);
        app.Accounts.Workspaces = [TestAccounts.Workspace("viewer")];
        using var late = app.With(app.Accounts.Token(issuedAt: Now.AddMinutes(-1), claims: new() { ["name"] = null }));
        Assert.Equal("Admin", Assert.Single(await WorkspacesAsync(late)).GetProperty("role").GetString());
        await using var db = database.Open();
        Assert.Equal("Ada L.", (await db.Accounts.SingleAsync()).Name);
    }

    [PostgresFact]
    public async Task Many_first_requests_at_once_store_one_person_and_one_workspace()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ada.GetAsync(Studio + "/products")));
        Assert.All(replies, reply => Assert.Equal(HttpStatusCode.OK, reply.StatusCode));
        await using var db = database.Open();
        Assert.Single(await db.Accounts.ToListAsync());
        Assert.Single(await db.Workspaces.ToListAsync());
        Assert.Single(await db.Memberships.ToListAsync());
    }

    [PostgresFact]
    public async Task A_plan_that_has_ended_takes_nothing_away_until_Accounts_says_what_follows()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.With(app.Accounts.Token(issuedAt: Now.AddMinutes(-3)));
        await WorkspacesAsync(ada);
        await using var db = database.Open();
        var person = (await db.Accounts.SingleAsync()).Id;
        async Task<Actor?> ResolveAsync()
        {
            await using var scope = app.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IAuthority>().ResolveAsync((await db.Workspaces.SingleAsync()).Id, person, default);
        }

        Assert.True((await ResolveAsync())!.Plan.HasFeature("agents"));
        var workspace = await db.Workspaces.SingleAsync();
        workspace.Plan = (WorkspaceEntitlements.Read(workspace.Plan, Now) with { ValidUntil = Now.AddMinutes(-1) }).Serialize();
        await db.SaveChangesAsync();
        app.Accounts.Away = true;
        await Assert.ThrowsAsync<AccountsUnavailableException>(ResolveAsync);

        (app.Accounts.Away, app.Accounts.Workspaces) = (false, [TestAccounts.Workspace(revision: 8, features: [])]);
        app.ForgetAnswers();
        Assert.False((await ResolveAsync())!.Plan.HasFeature("agents"));
    }

    [PostgresFact]
    public async Task Another_deployment_has_its_own_sign_in_and_plans()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database, new() { ["Instance:Id"] = "field-notes", ["Instance:Name"] = "Field notes" });
        using var wrong = app.SignIn();
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrong.GetAsync("/api/workspaces")).StatusCode);
        using var ada = app.With(app.Accounts.Token(client: "field-notes"));
        Assert.False(Assert.Single(await WorkspacesAsync(ada)).GetProperty("entitlements").GetProperty("included").GetBoolean());
        app.Accounts.Workspaces = [TestAccounts.Workspace(product: "field-notes")];
        using var included = app.With(app.Accounts.Token(client: "field-notes"));
        Assert.True(Assert.Single(await WorkspacesAsync(included)).GetProperty("entitlements").GetProperty("included").GetBoolean());
        var config = await included.GetFromJsonAsync<JsonElement>("/api/config");
        Assert.Equal(("Field notes", "field-notes"), (config.GetProperty("app").GetProperty("name").GetString(),
            config.GetProperty("signIn").GetProperty("clientId").GetString()));
        Assert.Equal("{\"ai\":{\"provider\":null,\"models\":[],\"matching\":null}}", config.GetProperty("settings").GetRawText());
        Assert.DoesNotContain("test-only", config.GetRawText());
    }
}
