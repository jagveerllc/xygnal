using System.Net;
using Jagveer.Platform.Runtime.Outbound;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xygnal.Application.Discovery;
using Xygnal.Infrastructure.Discovery;

namespace Xygnal.Tests.Discovery;

/// <summary>The starter directory: what comes with the app, its weekly refresh and the feeds that it suggests.</summary>
public sealed class DirectoryTests : IDisposable
{
    private static readonly CancellationToken ct = CancellationToken.None;
    private readonly XygnalDbContext db = TestDb.Create();
    private readonly FakeClock time = new();
    private readonly Actor actor = TestDb.Owner();
    private readonly Product product;
    private readonly XygnalHandlers app;

    /// <summary>What the download answers by topic, for 2027. Every other file doesn't exist.</summary>
    private readonly Dictionary<string, string> files = [];
    private readonly List<Uri> requests = [];
    private bool offline;

    /// <summary>What every answer waits for, if anything.</summary>
    private TaskCompletionSource? answering;

    public DirectoryTests()
    {
        app = new(db, new TestAuthority(actor), time, services =>
        {
            services.AddSingleton(Options.Create(new DirectoryOptions { Refresh = true }));
            services.AddHttpClient(OutboundHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new Files(this));
        });
        product = new() { WorkspaceId = actor.WorkspaceId, Name = "Example Lab", Audience = "Physics teachers, Python developers", Problem = "Explain simulations" };
        db.Workspaces.Add(new() { Id = actor.WorkspaceId, ExternalId = actor.ExternalId });
        db.Products.Add(product);
        db.SaveChanges();
    }

    public void Dispose()
    {
        app.Dispose();
        db.Dispose();
    }

    private Task<SourceView> Connect(Product? to = null) => app.Send(new ConnectSourceCommand(actor, new((to ?? product).Id, "directory")));

    private async Task<OpportunityView> Find(string title) =>
        Assert.Single((await app.Send(new ListOpportunitiesQuery(actor, product.Id, title))).Items);

    private Task<bool> Refresh() => app.Create<DiscoveryScheduler>(app.Create<SubscriptionClient>()).RunOnceAsync(ct);

    [Fact]
    public void EveryBundledEntryCanBeUsed()
    {
        Assert.Equal(StarterDirectory.Venues.Count, StarterDirectory.Venues.DistinctBy(v => v.Url).Count());
        Assert.All(StarterDirectory.Venues, v =>
        {
            Assert.Contains(v.Kind, StarterDirectory.Kinds);
            Assert.NotNull(WebAddress.Fetchable(v.Url));
            Assert.True(v.Feed == null || WebAddress.Fetchable(v.Feed) != null, v.Feed);
            Assert.EndsWith(".", v.Text);
        });
        Assert.All(StarterDirectory.Conferences, topic => Assert.Contains(topic.Key, StarterDirectory.Topics.Keys));
        var editions = StarterDirectory.Conferences.Values.SelectMany(c => c).DistinctBy(c => c.Url).Count();
        Assert.Equal(StarterDirectory.Venues.Count + editions, StarterDirectory.Rows(StarterDirectory.Conferences, time.Value).Count);
    }

    [Fact]
    public async Task AnEventIsListedOnceWithItsTopicsAndDates()
    {
        await Connect();
        var call = await Find("CityAI");
        Assert.Equal(("event", new DateOnly(2026, 12, 31), 1), (call.Kind, call.Deadline, call.SignalCount));
        Assert.Equal("Conference on data and Python, 21 April 2027 in London, U.K. Call for proposals until 31 December 2026.", call.Text);
        Assert.Equal("https://sessionize.com/cityai2027/", call.Url);
        // Without a call its own date is the one that counts.
        Assert.Equal(new DateOnly(2027, 2, 3), (await Find("Daytona Compute 2027")).Deadline);
    }

    [Fact]
    public async Task WhatHasClosedStaysOut()
    {
        time.Value = DateTimeOffset.Parse("2027-02-06T00:00:00Z");
        await Connect();
        Assert.Equal(["Accelerate Tomorrow AI Summit 2027", "JSNation 2027", "ProductWorld 2027"],
            (await app.Send(new ListOpportunitiesQuery(actor, Kind: "event", Limit: 100))).Items.Where(o => o.Deadline != null).Select(o => o.Title).Order());
    }

    [Fact]
    public async Task PlacesCanBeFilteredByKindAndDontGetOld()
    {
        await Connect();
        await app.Send(new ImportObservationsCommand(actor, new(product.Id, "manual", false, "Python question?")));
        var groups = await app.SendAll(cursor => new ListOpportunitiesQuery(actor, Kind: "group", Cursor: cursor));
        Assert.All(groups, o => Assert.Equal("group", o.Kind));
        Assert.Equal(StarterDirectory.Venues.Count(v => v.Kind == "group"), groups.Count);
        Assert.Equal(groups.Count, (await app.SendAll(cursor => new ListSignalsQuery(actor, Kind: "group", Cursor: cursor))).Count);
        Assert.Equal("Python question?", Assert.Single((await app.Send(new ListOpportunitiesQuery(actor, Kind: "post"))).Items).Title);
        Assert.Equal(400, await app.Refused(new ListOpportunitiesQuery(actor, Kind: "profile")));

        var newsletter = await Find("Python Weekly");
        Assert.Equal("Get to know a few issues, then pitch something its audience can use.", newsletter.NextStep);
        time.Value = time.Value.AddDays(200);
        await app.Service<Ingestion>().RematchAsync(product, ct);
        await db.SaveChangesAsync(ct);
        Assert.DoesNotContain("days old", (await Find("Python Weekly")).Reason);
        Assert.Contains("days old", (await Find("Python question?")).Reason);
    }

    [Fact]
    public async Task TheWorkerDownloadsNewConferencesOnceForAllSources()
    {
        files["python"] = """
            [{"name":"PyExample","url":"https://py.example.org/","startDate":"2027-09-01","endDate":"2027-09-03","city":"Oslo","country":"Norway",
              "cfpUrl":"https://py.example.org/cfp","cfpEndDate":"2027-04-01"},
             {"name":"Broken","url":"javascript:alert(1)","startDate":"2027-09-01"}, {"url":"https://nameless.example.org","startDate":"2027-09-01"}]
            """;
        files["css"] = "[]";
        await Connect();
        Assert.Empty((await app.Send(new ListOpportunitiesQuery(actor, product.Id, "PyExample"))).Items);

        Assert.True(await Refresh());
        Assert.Equal(new DateOnly(2027, 4, 1), (await Find("PyExample 2027")).Deadline);
        Assert.All(requests, url => Assert.Equal(ConferenceList.Host, url.Host));
        Assert.Equal(2 * StarterDirectory.Topics.Count, requests.Count);
        var source = Assert.Single((await app.Send(new ListSourcesQuery(actor))).Items);
        Assert.Equal(("ready", time.Value.AddDays(7)), (source.Status, source.NextRunAt));

        var other = new Product { WorkspaceId = actor.WorkspaceId, Name = "Other", Audience = "Developers", Problem = "Testing" };
        db.Products.Add(other);
        await db.SaveChangesAsync(ct);
        await Connect(other);
        Assert.True(await Refresh());
        Assert.Equal(2, (await app.Send(new ListOpportunitiesQuery(actor, null, "PyExample"))).Items.Count);
        Assert.Equal(2 * StarterDirectory.Topics.Count, requests.Count);
    }

    [Fact]
    public async Task SourcesThatAreReadAtTheSameTimeWaitForOneDownload()
    {
        files["python"] = """[{"name":"PyExample","url":"https://py.example.org/","startDate":"2027-09-01"}]""";
        answering = new();
        var list = app.Service<ConferenceList>();
        var readers = Enumerable.Range(0, 4).Select(_ => list.CurrentAsync(ct)).ToArray();
        Assert.All(readers, reader => Assert.False(reader.IsCompleted));
        answering.SetResult();
        Assert.All(await Task.WhenAll(readers), found => Assert.Contains(found["python"], c => c.Name == "PyExample"));
        Assert.Equal(2 * StarterDirectory.Topics.Count, requests.Count);
    }

    [Fact]
    public async Task APlaceThatLeftTheDirectoryIsWithdrawn()
    {
        await Connect();
        var signal = await db.Signals.SingleAsync(s => s.Title == "Python Weekly", ct);
        (signal.Url, signal.Key) = ("https://closed.example.org/", Hashing.Sha256(ObservationReader.GroupKey(new("Closed", null, "https://closed.example.org/"))));
        await db.SaveChangesAsync(ct);
        var before = await db.Signals.CountAsync(ct);
        Assert.True(await Refresh());
        Assert.False(await db.Signals.AnyAsync(s => s.Url == "https://closed.example.org/", ct));
        // The one that is listed came back.
        Assert.Equal((before, before), (await db.Signals.CountAsync(ct), (await db.Sources.SingleAsync(ct)).ItemCount));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "<html>Moved</html>")]
    [InlineData(false, null)]
    public async Task WithoutAUsableAnswerTheListStays(bool unreachable, string? answer)
    {
        offline = unreachable;
        if (answer != null) files["css"] = answer;
        await Connect();
        Assert.True(await Refresh());
        var source = Assert.Single((await app.Send(new ListSourcesQuery(actor))).Items);
        Assert.Equal(("ready", null), (source.Status, source.Message));
        Assert.Equal("event", (await Find("CityAI")).Kind);
    }

    [Fact]
    public async Task ItSuggestsTheFeedsThatFitAndThatAreNotReadYet()
    {
        (product.Audience, product.Problem) = ("Freelancers", "Write invoices and get paid by clients");
        await db.SaveChangesAsync(ct);
        Task<IReadOnlyList<Venue>> Suggest() => app.Send(new ListSuggestionsQuery(actor, product.Id));
        var first = (await Suggest())[0];
        Assert.Equal("Freelancing on Stack Exchange", first.Title);
        await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", first.Title, first.Feed, Authorized: true)));
        var rest = await Suggest();
        Assert.DoesNotContain(first, rest);
        Assert.NotEmpty(rest);

        // The AI model knows better than the words.
        await Connect();
        var refused = await db.Opportunities.SingleAsync(o => o.Title == rest[0].Title, ct);
        var better = await db.Opportunities.SingleAsync(o => o.Title == "Woodworking on Stack Exchange", ct);
        (refused.Fit, better.Fit) = (0, 3);
        await db.SaveChangesAsync(ct);
        Assert.Equal(better.Title, (await Suggest())[0].Title);
        Assert.DoesNotContain(refused.Title, (await Suggest()).Select(v => v.Title));
    }

    [Fact]
    public async Task OnlyAdminsGetSuggestions()
    {
        actor.Role = "Member";
        Assert.Equal(403, await app.Refused(new ListSuggestionsQuery(actor, product.Id)));
    }

    private sealed class Files(DirectoryTests test) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (test.offline) throw new HttpRequestException("No network.");
            test.requests.Add(request.RequestUri!);
            if (test.answering is { } answering) await answering.Task;
            var found = request.RequestUri!.AbsolutePath.Contains("/2027/") ? test.files.GetValueOrDefault(Path.GetFileNameWithoutExtension(request.RequestUri.AbsolutePath)) : null;
            return found == null ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new StringContent(found) };
        }
    }
}
