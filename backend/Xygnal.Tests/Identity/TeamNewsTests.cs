using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jagveer.Platform.Runtime.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xygnal.Application.Actions;
using Xygnal.Application.Ai;
using Xygnal.Application.Discovery;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;
using Xygnal.Domain.Identity;
using Xygnal.Infrastructure.Discovery;
using Xygnal.Tests.Ai;
using static Xygnal.Tests.TestApp;

namespace Xygnal.Tests.Identity;

/// <summary>What the workspace's own channel in Slack or elsewhere is told. The shared packages send it.</summary>
public sealed class TeamNewsTests
{
    private const string ChannelUrl = Studio + "/channel";

    private static object Slack(params string[] events) => new { format = "slack", address = "https://hooks.slack.com/services/T1/B1/x1y2", events, enabled = true };

    private static async Task<bool> PassAsync(TestApp app, TestAi? ai = null)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await ActivatorUtilities.CreateInstance<MatchNews>(scope.ServiceProvider, (ai ?? TestAi.Off).Models, Options.Create((ai ?? TestAi.Off).Limits)).RunOnceAsync(default);
    }

    /// <summary>What waits to be sent, by its text.</summary>
    private static async Task<Dictionary<string, JsonElement>> PostsAsync(PostgresFixture database)
    {
        await using var db = database.Open();
        var messages = await db.Database.SqlQuery<string>($"""SELECT "Message" AS "Value" FROM "ChannelPosts" ORDER BY "CreatedAt" """).ToListAsync();
        return messages.Select(message => JsonSerializer.Deserialize<JsonElement>(message)).ToDictionary(message => message.GetProperty("text").GetString()!);
    }

    private static async Task<Product> SeedAsync(PostgresFixture database, bool sample = false)
    {
        await using var db = database.Open();
        var product = new Product { WorkspaceId = (await db.Workspaces.SingleAsync()).Id, Name = sample ? "Example" : "Foxtrot", IsSample = sample };
        db.Add(product);
        await db.SaveChangesAsync();
        return product;
    }

    private static async Task AddAsync(PostgresFixture database, params Opportunity[] matches)
    {
        await using var db = database.Open();
        db.AddRange(matches);
        await db.SaveChangesAsync();
    }

    private static Opportunity Match(Product product, string title, string status = "new", string recommendation = "act") => new()
    {
        WorkspaceId = product.WorkspaceId, ProductId = product.Id, Key = title, Title = title, Status = status, Recommendation = recommendation,
        Reason = "Asks for it.", NextStep = "Check the rules.", Score = 50, AllowExport = true, FoundAt = DateTimeOffset.UtcNow
    };

    [PostgresFact]
    public async Task Good_new_matches_and_near_deadlines_are_told_once()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        Assert.Equal(HttpStatusCode.NoContent, (await ada.GetAsync(ChannelUrl)).StatusCode);
        var product = await SeedAsync(database);
        await AddAsync(database, Match(product, "Before the channel"));
        Assert.False(await PassAsync(app));
        await ReadAsync(await ada.PutAsJsonAsync(ChannelUrl, Slack("match.found", "match.deadline")));

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var soon = Match(product, "Call for talks", "qualified");
        soon.Deadline = today.AddDays(3);
        var later = Match(product, "Later", "qualified");
        later.Deadline = today.AddDays(6);
        var done = Match(product, "Done", "qualified");
        done.Deadline = today;
        var quiet = Match(product, "Quiet");
        quiet.AllowExport = false;
        await AddAsync(database, Match(product, "Who knows a tool?"), quiet, Match(product, "Perhaps", recommendation: "investigate"),
            Match(product, "Dismissed", "dismissed"), Match(await SeedAsync(database, sample: true), "An example"), soon, later, done);
        await using (var db = database.Open())
        {
            db.Add(new WorkItem { WorkspaceId = product.WorkspaceId, ProductId = product.Id, OpportunityId = done.Id, Title = "Done", Status = "completed" });
            await db.SaveChangesAsync();
        }

        Assert.True(await PassAsync(app));
        Assert.False(await PassAsync(app));
        var posts = await PostsAsync(database);
        var day = $"Deadline on {soon.Deadline.Value.ToString("d MMMM", CultureInfo.InvariantCulture)}: Call for talks";
        Assert.Equal(new[] { "New match: Who knows a tool?", "New match from a source for internal use", day }.Order(), posts.Keys.Order());
        var post = posts["New match: Who knows a tool?"];
        Assert.Equal(("match.found", "Foxtrot · Studio", "Asks for it."),
            (post.GetProperty("event").GetString(), post.GetProperty("place").GetString(), post.GetProperty("detail").GetString()));
        Assert.StartsWith("https://xygnal.example.org/w/studio/explore?id=", post.GetProperty("url").GetString());
        Assert.Equal("Check the rules.", posts[day].GetProperty("detail").GetString());
        // Nothing of a source for internal use leaves the app.
        Assert.DoesNotContain("Quiet", posts["New match from a source for internal use"].ToString());
        Assert.False(posts["New match from a source for internal use"].TryGetProperty("detail", out _));

        // Another deadline is news again. More than a few matches at once are counted.
        await using (var db = database.Open())
            await db.Opportunities.Where(o => o.Id == soon.Id).ExecuteUpdateAsync(set => set.SetProperty(o => o.Deadline, today.AddDays(1)));
        await AddAsync(database, [.. Enumerable.Range(1, MatchNews.Posts + 2).Select(i => Match(product, "Post " + i))]);
        Assert.True(await PassAsync(app));
        posts = await PostsAsync(database);
        Assert.Contains("Deadline tomorrow: Call for talks", posts.Keys);
        Assert.Equal(MatchNews.Posts, posts.Keys.Count(text => text.StartsWith("New match: Post")));
        Assert.Equal($"https://xygnal.example.org/w/studio/explore?status=new&productId={product.Id}", posts["New matches: 2 more"].GetProperty("url").GetString());

        // Everything goes with the workspace.
        await using (var db = database.Open()) await db.Workspaces.ExecuteDeleteAsync();
        Assert.Empty(await PostsAsync(database));
    }

    [PostgresFact]
    public async Task A_match_waits_for_the_AI_model_while_it_can_be_asked()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        await ReadAsync(await ada.PutAsJsonAsync(ChannelUrl, Slack("match.found")));
        var product = await SeedAsync(database);
        var waits = Match(product, "Waits");
        waits.Unjudged = true;
        var asked = Match(product, "Asked");
        asked.JudgedAt = DateTimeOffset.UtcNow;
        await AddAsync(database, waits, asked);
        var ai = TestAi.Priced();
        ai.Limits.MatchPosts = true;
        Assert.False(await PassAsync(app, ai));
        await using (var db = database.Open())
        {
            await db.Opportunities.Where(o => o.Id == asked.Id).ExecuteUpdateAsync(set => set.SetProperty(o => o.Fit, 3));
            Assert.True(await PassAsync(app, ai));
            Assert.Equal(["New match: Asked"], (await PostsAsync(database)).Keys);
            // Without credit the words decide.
            await db.Products.ExecuteUpdateAsync(set => set.SetProperty(p => p.MatchProblem, "usage-limit"));
        }
        Assert.True(await PassAsync(app, ai));
        Assert.Equal(2, (await PostsAsync(database)).Count);
    }

    /// <summary>One workspace in memory, with a channel that wants to hear about everything.</summary>
    private static (XygnalDbContext Db, Actor Actor, Product Product, FakeChannels Channels, XygnalHandlers App) InMemory(FakeClock clock)
    {
        var (db, actor, channels) = (TestDb.Create(), TestDb.Owner(), new FakeChannels());
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Foxtrot" };
        db.AddRange(new Workspace { Id = actor.WorkspaceId, ExternalId = actor.ExternalId, Name = "Studio", Slug = "studio" }, product,
            new Account { Id = actor.UserId, Sub = "ada", Name = "Ada" });
        db.SaveChanges();
        return (db, actor, product, channels, new XygnalHandlers(db, new TestAuthority(actor), clock, services => services.AddSingleton<IChannels>(channels)));
    }

    [Fact]
    public async Task A_review_that_waits_is_told_without_who_it_is_for()
    {
        var (db, actor, product, channels, app) = InMemory(new());
        using var _ = app;
        await using var __ = db;
        var quiet = Match(product, "Quiet", "qualified");
        quiet.AllowExport = false;
        var contact = new Contact { WorkspaceId = product.WorkspaceId, ProductId = product.Id, Name = "Grace" };
        WorkItem Action(string title) => new() { WorkspaceId = product.WorkspaceId, ProductId = product.Id, Title = title, OpenKey = title };
        var (reply, talk, thanks) = (Action("Write the talk"), Action("Reply to Quiet"), Action("Thank Grace"));
        (talk.OpportunityId, thanks.ContactId) = (quiet.Id, contact.Id);
        db.AddRange(quiet, contact, reply, talk, thanks);
        await db.SaveChangesAsync();
        foreach (var action in new[] { reply, talk, thanks }) await app.Send(new DecideActionCommand(actor, action.Id, "submit", new(action.Revision)));
        Assert.Equal(["Ada asks for a review: Write the talk", "Ada asks for a review: An action for a match from a source for internal use",
            "Ada asks for a review: An action for a contact"], channels.Posts.Select(post => post.Text));
        Assert.Equal($"https://xygnal.example.org/w/studio/actions?actionId={reply.Id}", channels.Posts[0].Url);

        actor.IsPersonal = true;
        var alone = Action("Alone");
        db.Add(alone);
        await db.SaveChangesAsync();
        await app.Send(new DecideActionCommand(actor, alone.Id, "submit", new(alone.Revision)));
        Assert.Equal(3, channels.Posts.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, 1)]
    [InlineData(HttpStatusCode.Gone, 1)]
    [InlineData(HttpStatusCode.InternalServerError, DiscoveryScheduler.StoppedAfter)]
    public async Task A_source_that_stops_is_told_once(HttpStatusCode answer, int attempts)
    {
        var clock = new FakeClock();
        var (db, actor, product, channels, app) = InMemory(clock);
        using var _ = app;
        await using var __ = db;
        await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", "Forum", "https://example.org/feed", Authorized: true)));
        var scheduler = app.Create<DiscoveryScheduler>(TestSite.Client(_ => new(answer)));
        for (var attempt = 1; attempt <= attempts + 2; attempt++)
        {
            Assert.Equal(attempt > attempts, channels.Posts.Count == 1);
            await scheduler.RunOnceAsync(default);
            clock.Value = clock.Value.AddDays(2);
        }
        var post = Assert.Single(channels.Posts);
        Assert.Equal(("source.stopped", "Forum stopped working"), (post.Event, post.Text));
        Assert.Equal((await db.Sources.SingleAsync()).Message, post.Detail);
    }

    [PostgresFact]
    public async Task Only_admins_set_the_channel_up()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        var (key, _, _) = await app.CreateKeyAsync("read", "triage", "drafts", "outcomes");
        using var _ = key;
        Assert.Equal(HttpStatusCode.Forbidden, (await key.GetAsync(ChannelUrl)).StatusCode);
        using var ada = app.SignIn();
        var saved = await ReadAsync(await ada.PutAsJsonAsync(ChannelUrl, Slack("match.found", "match.deadline", "source.stopped", "action.review")));
        Assert.Equal("hooks.slack.com/…x1y2", saved.GetProperty("addressHint").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await ada.PutAsJsonAsync(ChannelUrl, Slack("contact.added"))).StatusCode);

        app.Accounts.Workspaces = [TestAccounts.Workspace("member", revision: 8)];
        using var member = app.SignIn();
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(ChannelUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.DeleteAsync(ChannelUrl)).StatusCode);

        // Nobody else reviews what a person does in their own workspace.
        app.Accounts.Workspaces = [TestAccounts.Workspace("owner", revision: 9, id: "ws_ada", slug: "ada", kind: "personal")];
        using var alone = app.SignIn();
        Assert.Equal(HttpStatusCode.BadRequest, (await alone.PutAsJsonAsync("/api/workspaces/ada/channel", Slack("action.review"))).StatusCode);
        await ReadAsync(await alone.PutAsJsonAsync("/api/workspaces/ada/channel", Slack("match.found")));
    }
}
