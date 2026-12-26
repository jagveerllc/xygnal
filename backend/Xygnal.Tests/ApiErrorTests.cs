using System.Net;
using System.Net.Http.Json;
using static Xygnal.Tests.TestApp;

namespace Xygnal.Tests;

public sealed class ApiErrorTests
{
    [PostgresFact]
    public async Task Every_refusal_is_a_problem_with_a_type()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var anonymous = app.CreateClient();
        await RefusedAsync(await anonymous.GetAsync("/api/workspaces"), 401, "unauthorized");
        await RefusedAsync(await anonymous.GetAsync("/api/nothing-here"), 404, "not-found");
        await RefusedAsync(await anonymous.PostAsJsonAsync("/api/v1/events", new { }), 401, "unauthorized");
        using var ada = app.SignIn();
        var invalid = await RefusedAsync(await ada.PostAsJsonAsync(Studio + "/products",
            new { name = "Studio", audience = "Teachers", problem = "Reporting", goal = "Create a report", url = "http://example.org" }), 400, "invalid-request");
        Assert.True(invalid.GetProperty("errors").TryGetProperty("input.url", out _));

        // For a few seconds after signing up, until Accounts has written the first workspace.
        using var early = app.With(app.Accounts.Token(claims: new() { ["workspaces"] = null }));
        var notReady = await RefusedAsync(await early.GetAsync("/api/workspaces"), 403, "account-not-ready");
        Assert.StartsWith("https://account.example.org/", notReady.GetProperty("links").GetProperty("account").GetString());
    }

    [PostgresFact]
    public async Task A_limit_says_what_to_do_and_links_to_an_upgrade()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        app.Accounts.Workspaces = [TestAccounts.Workspace(limits: new() { ["products"] = 1 })];
        using var ada = app.SignIn();
        var product = new { name = "Studio", audience = "Teachers", problem = "Reporting", goal = "Create a report", url = "https://example.org" };
        Assert.Equal(HttpStatusCode.OK, (await ada.PostAsJsonAsync(Studio + "/products", product)).StatusCode);
        var body = await RefusedAsync(await ada.PostAsJsonAsync(Studio + "/products", product), 402, "limit-reached");
        Assert.Equal("This workspace has reached its limit of 1 product. Delete one or upgrade.", body.GetProperty("detail").GetString());
        Assert.Equal(("products", 1), (body.GetProperty("limit").GetString(), body.GetProperty("max").GetInt32()));
        Assert.Equal("https://account.example.org/billing?product=xygnal", body.GetProperty("links").GetProperty("upgrade").GetString());
    }

    [Theory]
    [InlineData("sources", 5, "This workspace has reached its limit of 5 connected sources. Remove one or upgrade.")]
    [InlineData("contacts", 0, "This workspace's plan doesn't include contacts. Upgrade to add them.")]
    [InlineData("events", 1000, "This workspace has reached its limit of 1000 product events a month. Upgrade or wait until next month.")]
    [InlineData("messages", 50, "This workspace has reached its limit of 50 messages a month. Upgrade or wait until next month.")]
    public void Each_limit_has_its_own_sentence(string limit, int max, string sentence)
    {
        var actor = TestDb.Owner();
        actor.SetLimit(limit, max);
        Assert.Equal(sentence, Assert.Throws<LimitReachedException>(() => actor.RequireRoom(limit, max)).Message);
        actor.SetLimit(limit, max + 1);
        actor.RequireRoom(limit, max);
        actor.SetLimit(limit, null);
        actor.RequireRoom(limit, int.MaxValue);
    }
}
