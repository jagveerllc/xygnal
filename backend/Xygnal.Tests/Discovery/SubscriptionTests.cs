using System.Net;
using Jagveer.Platform.Runtime.Outbound;
using Xygnal.Application.Discovery;
using Xygnal.Domain.Discovery;
using Xygnal.Infrastructure.Discovery;
using static Xygnal.Tests.TestSite;

namespace Xygnal.Tests.Discovery;

public sealed class SubscriptionTests
{
    private const string Feed = """
        <feed xmlns="http://www.w3.org/2005/Atom">
          <entry><id>one</id><title>Physics question?</title><summary>&lt;b&gt;No markup&lt;/b&gt;</summary>
            <link href="/sample"/><updated>2026-12-12T08:00:00Z</updated></entry>
        </feed>
        """;

    [Theory]
    [InlineData("http://example.org")]
    [InlineData("https://metadata.google.internal")]
    [InlineData("https://user:secret@example.org")]
    [InlineData("https://example.org/#part")]
    [InlineData("https://10.1.1.1")]
    [InlineData("file:///source")]
    public void SourceLocationsMustBePublicAndCredentialFree(string url) =>
        Assert.Null(WebAddress.Fetchable(url));

    [Fact]
    public async Task FetchChecksRedirectsAndMaximumResponseSize()
    {
        var source = new Source { Kind = "feed", Url = "https://example.org/feed" };
        HttpResponseMessage Redirect(string to) => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(to) } };
        foreach (var elsewhere in new[] { "https://other.example.org/", "http://example.org/feed", "https://example.org:8443/feed" })
            await Assert.ThrowsAsync<OutboundException>(() => Client(_ => Redirect(elsewhere)).FetchAsync(source, default));
        await Assert.ThrowsAsync<OutboundException>(() =>
            Client(_ => Ok(new string('x', CsvFile.MaxBytes + 1))).FetchAsync(source, default));
        var moved = await Client(request => request.RequestUri!.AbsolutePath == "/feed" ? Redirect("https://example.org/atom.xml") : Ok(Feed))
            .FetchAsync(source, default);
        Assert.Equal((HttpStatusCode.OK, Feed, "\"test\""), (moved.Status, moved.Body, moved.ETag));
    }

    /// <summary>What a draft of the product's profile is made from. Whoever asks for one gets a sentence, not a failure.</summary>
    [Fact]
    public async Task APageWithoutTextIsNotRead()
    {
        foreach (var body in new[] { "", "<script>start()</script>" })
            Assert.Null(await Client(_ => Ok(body)).ReadAsync("https://example.org/", default));
        Assert.Null(await Client(_ => new(HttpStatusCode.NotFound)).ReadAsync("https://example.org/", default));
        Assert.Equal("Get paid", (await Client(_ => Ok("<h1>Get paid</h1>")).ReadAsync("https://example.org/", default))!.Text);
    }

    [Fact]
    public void ParsePreventsExternalEntitiesQuarantinesBadRowsAndStripsMarkup()
    {
        var source = new Source { Kind = "feed", Url = "https://example.org/feed" };
        var now = new FakeClock().Value;
        Assert.Throws<InvalidDataException>(() => SubscriptionParser.Parse(source, """
            <!DOCTYPE x [ <!ENTITY xxe SYSTEM "file:///no-access"> ]><rss>&xxe;</rss>
            """, now));
        var result = SubscriptionParser.Parse(source, Feed.Replace("</feed>", "<entry><bad/></entry></feed>"), now);
        Assert.Single(result.Errors);
        var row = Assert.Single(result.Items);
        Assert.Equal("No markup", row.Text);
        Assert.Equal("https://example.org/sample", row.Url);
        var rss = SubscriptionParser.Parse(source, "<rss><channel><item><title>Profile</title></item></channel></rss>", now);
        Assert.Equal("Profile", Assert.Single(rss.Items).Title);
        var tombstones = SubscriptionParser.Parse(source, """
            <feed><deleted-entry ref="one" when="invalid"/>
            <deleted-entry ref="two" when="2026-12-12T08:00:00Z"/></feed>
            """, now);
        Assert.Empty(tombstones.Errors);
        Assert.True(Assert.Single(tombstones.Items).Withdrawn);
        Assert.Equal("two", tombstones.Items[0].Key);
        var many = string.Concat(Enumerable.Range(0, CsvFile.MaxRows + 5).Select(i => $"<item><title>Post {i}</title></item>"));
        var cut = SubscriptionParser.Parse(source, $"<rss><channel>{many}</channel></rss>", now);
        Assert.Equal((CsvFile.MaxRows, CsvFile.MaxRows + 1), (cut.Items.Count, Assert.Single(cut.Errors).Row));
        source.Kind = "page";
        var page = SubscriptionParser.Parse(source, "<title>Association</title><script>ignored</script><p>Apply</p>", now);
        Assert.Equal("Association Apply", Assert.Single(page.Items).Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceRechecksCustomCadenceAfterFetching(bool editedDuringFetch)
    {
        var options = new DbContextOptionsBuilder<XygnalDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new XygnalDbContext(options);
        var actor = TestDb.Owner();
        actor.SetLimit("source_interval_hours", 2);
        var clock = new FakeClock();
        using var app = new XygnalHandlers(db, new TestAuthority(actor), clock);
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics" };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", Url: "https://example.org/feed", Authorized: true)));
        var source = await db.Sources.SingleAsync();
        Assert.Equal(2, source.IntervalHours);
        source.LastSuccessAt = clock.Value.AddHours(-3);
        await db.SaveChangesAsync();
        var client = Client(_ =>
        {
            if (editedDuringFetch)
            {
                // Commit independently so the worker still tracks the old revision.
                using var editor = new XygnalDbContext(options);
                var edited = editor.Sources.Single();
                edited.Name = "New name";
                edited.Revision++;
                editor.SaveChanges();
            }
            actor.SetLimit("source_interval_hours", 12);
            return Ok(Feed);
        });
        var scheduler = app.Create<DiscoveryScheduler>(client);
        Assert.True(await scheduler.RunOnceAsync(default));
        db.ChangeTracker.Clear();
        source = await db.Sources.SingleAsync();
        if (editedDuringFetch) Assert.Equal("New name", source.Name);
        Assert.Equal(clock.Value.AddHours(9), source.NextRunAt);
        Assert.Equal(12, source.IntervalHours);
        Assert.Equal(0, source.Failures);
        Assert.Null(source.Lease);
        Assert.Null(source.LeaseUntil);
        Assert.Null(source.ETag);
        Assert.Empty(db.Signals);
    }

    [Fact]
    public async Task LeaseExpiryBackoffReplayAndReauthorization()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var clock = new FakeClock();
        using var app = new XygnalHandlers(db, new TestAuthority(actor), clock);
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics" };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        var body = new SourceRequest(product.Id, "feed", Url: "https://example.org/feed", Authorized: true);
        await app.Send(new ConnectSourceCommand(actor, body));
        var source = await db.Sources.SingleAsync();
        source.Lease = Guid.NewGuid();
        source.LeaseUntil = clock.Value.AddMinutes(1);
        await db.SaveChangesAsync();
        var pass = 0;
        var client = Client(req =>
        {
            if (++pass == 1)
                return new(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromHours(6)) } };
            if (pass == 2) return Ok(Feed);
            Assert.Single(req.Headers.IfNoneMatch);
            if (pass == 3) return Ok(Feed.Replace("2026-12-12", "2026-12-01").Replace("Physics", "Stale"));
            if (pass == 4) actor.Role = "Viewer";
            return Ok(Feed.Replace("2026-12-12", "2026-12-16").Replace("Physics", "Unauthorized"));
        });
        var scheduler = app.Create<DiscoveryScheduler>(client);
        Assert.False(await scheduler.RunOnceAsync(default));
        // Whoever held the lease never came back.
        clock.Value = clock.Value.AddMinutes(2);
        Assert.True(await scheduler.RunOnceAsync(default));
        source = await db.Sources.SingleAsync();
        Assert.Equal(("failed", 1, 0), (source.Status, source.Failures, pass));
        clock.Value = source.NextRunAt!.Value;
        Assert.True(await scheduler.RunOnceAsync(default));
        source = await db.Sources.SingleAsync();
        Assert.Equal("failed", source.Status);
        Assert.Equal(clock.Value.AddHours(6), source.NextRunAt);
        Assert.Null(source.ETag);
        var paused = await app.Send(new ChangeSourceCommand(actor, source.Id, "pause", source.Revision));
        var resumed = await app.Send(new ChangeSourceCommand(actor, source.Id, "resume", paused.Revision));
        Assert.Equal(clock.Value.AddHours(6), resumed.NextRunAt);
        Assert.False(await scheduler.RunOnceAsync(default));
        clock.Value = source.NextRunAt!.Value;
        Assert.True(await scheduler.RunOnceAsync(default));
        Assert.Single(db.Signals);
        Assert.NotNull((await db.Sources.SingleAsync()).ETag);
        clock.Value = clock.Value.AddDays(1);
        Assert.True(await scheduler.RunOnceAsync(default));
        Assert.Equal("Physics question?", (await db.Signals.SingleAsync()).Title);
        clock.Value = clock.Value.AddDays(1);
        Assert.True(await scheduler.RunOnceAsync(default));
        Assert.Equal("paused", (await db.Sources.SingleAsync()).Status);
        Assert.Equal("Physics question?", (await db.Signals.SingleAsync()).Title);
        clock.Value = clock.Value.AddDays(100);
        Assert.Empty((await app.Send(new ListOpportunitiesQuery(actor, product.Id))).Items);
        Assert.True(await scheduler.RunOnceAsync(default));
        Assert.Empty(db.Sources);
        Assert.Empty(db.Signals);
    }

    [Fact]
    public async Task A_source_that_never_finishes_waits_longer_each_time()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var clock = new FakeClock();
        using var app = new XygnalHandlers(db, new TestAuthority(actor), clock);
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics" };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", Url: "https://example.org/feed", Authorized: true)));
        var (fetches, slow) = (0, true);
        var scheduler = app.Create<DiscoveryScheduler>(Client(_ =>
        {
            fetches++;
            if (slow) clock.Value = clock.Value.AddMinutes(3);
            return Ok(Feed);
        }));
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            Assert.True(await scheduler.RunOnceAsync(default));
            Assert.True(await scheduler.RunOnceAsync(default));
            var source = await db.Sources.SingleAsync();
            Assert.Equal((attempt, "failed", attempt), (fetches, source.Status, source.Failures));
            Assert.InRange((source.NextRunAt!.Value - clock.Value).TotalMinutes, Math.Pow(2, attempt), Math.Pow(2, attempt) + 1);
            Assert.Empty(db.Signals);
            clock.Value = source.NextRunAt.Value;
        }
        slow = false;
        Assert.True(await scheduler.RunOnceAsync(default));
        var ready = await db.Sources.SingleAsync();
        Assert.Equal(("ready", 0), (ready.Status, ready.Failures));
        Assert.Single(db.Signals);
    }

    [Fact]
    public async Task Editing_a_source_during_a_fetch_discards_the_response_without_stranding_the_lease()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var clock = new FakeClock();
        using var app = new XygnalHandlers(db, new TestAuthority(actor), clock);
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics" };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", Url: "https://example.org/feed", Authorized: true)));
        var client = Client(_ =>
        {
            // A settings change commits a new revision while the request is away.
            var source = db.Sources.Single();
            source.Name = "New name";
            source.Revision++;
            db.SaveChanges();
            return Ok(Feed);
        });
        Assert.True(await app.Create<DiscoveryScheduler>(client).RunOnceAsync(default));
        db.ChangeTracker.Clear();
        var edited = await db.Sources.SingleAsync();
        Assert.Equal("New name", edited.Name);
        Assert.Null(edited.Lease);
        Assert.Null(edited.LeaseUntil);
        Assert.Null(edited.ETag);
        Assert.Empty(db.Signals);
        clock.Value = edited.NextRunAt!.Value;
        Assert.True(await app.Create<DiscoveryScheduler>(Client(_ => Ok(Feed))).RunOnceAsync(default));
        Assert.Single(db.Signals);
        Assert.Equal(0, (await db.Sources.SingleAsync()).Failures);
    }

    [Fact]
    public async Task A_source_waits_without_blame_while_Accounts_cant_say_what_its_plan_is()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var clock = new FakeClock();
        var authority = new TestAuthority(actor) { Unknown = { actor.UserId } };
        using var app = new XygnalHandlers(db, authority, clock);
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics" };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", Url: "https://example.org/feed", Authorized: true)));
        var scheduler = app.Create<DiscoveryScheduler>(Client(_ => Ok(Feed)));
        Assert.True(await scheduler.RunOnceAsync(default));
        db.ChangeTracker.Clear();
        var source = await db.Sources.SingleAsync();
        Assert.Equal(("pending", null, 0, null), (source.Status, source.Message, source.Failures, source.Lease));
        Assert.False(await scheduler.RunOnceAsync(default));
        Assert.Equal(clock.Value.AddMinutes(5), source.NextRunAt);
        authority.Unknown.Clear();
        clock.Value = clock.Value.AddMinutes(5);
        Assert.True(await scheduler.RunOnceAsync(default));
        Assert.Equal("ready", (await db.Sources.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoRowsOrCursorAreCommittedIfTheFinalPermissionCheckFails(bool partial)
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var clock = new FakeClock();
        var calls = 0;
        using var app = new XygnalHandlers(db, new TestAuthority(actor, () => { if (++calls > 1) throw new RuleException(503, "Unavailable"); }), clock);
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics" };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", Url: "https://example.org/feed", Authorized: true)));
        var feed = partial ? Feed.Replace("</feed>", "<entry><bad/></entry></feed>") : Feed;
        var client = Client(_ => Ok(feed));
        var scheduler = app.Create<DiscoveryScheduler>(client);
        Assert.True(await scheduler.RunOnceAsync(default));
        db.ChangeTracker.Clear();
        var source = await db.Sources.SingleAsync();
        Assert.Equal("failed", source.Status);
        Assert.True(source.NextRunAt > clock.Value);
        Assert.Null(source.Lease);
        Assert.Null(source.ETag);
        Assert.Empty(db.Signals);
        Assert.Empty(db.Opportunities);
    }

    [Fact]
    public async Task AfterADowngradeTheOldestSourcesKeepRunning()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        actor.SetLimit("sources", 3);
        var clock = new FakeClock();
        using var app = new XygnalHandlers(db, new TestAuthority(actor), clock);
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics" };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        foreach (var name in new[] { "a", "b", "c" })
        {
            await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", name, $"https://example.org/{name}", true)));
            clock.Value = clock.Value.AddMinutes(1);
        }
        var fourth = new ConnectSourceCommand(actor, new(product.Id, "feed", "d", "https://example.org/d", true));
        Assert.Equal(402, await app.Refused(fourth));

        actor.SetLimit("sources", 2);
        var client = Client(_ => Ok(Feed));
        var scheduler = app.Create<DiscoveryScheduler>(client);
        for (var pass = 0; pass < 3; pass++) Assert.True(await scheduler.RunOnceAsync(default));
        var sources = (await app.Send(new ListSourcesQuery(actor))).Items.ToDictionary(s => s.Name);
        Assert.Equal(["ready", "ready", "paused"], new[] { "a", "b", "c" }.Select(name => sources[name].Status));
        Assert.Contains("runs 2 sources at once", sources["c"].Message);

        var resume = new ChangeSourceCommand(actor, sources["c"].Id, "resume", sources["c"].Revision);
        Assert.Equal(402, await app.Refused(resume));
        await app.Send(new ChangeSourceCommand(actor, sources["a"].Id, "pause", sources["a"].Revision));
        Assert.Equal("pending", (await app.Send(resume)).Status);
    }

    [Fact]
    public async Task OldEvidenceLosesItsScoreWithoutAnyChange()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var clock = new FakeClock();
        using var app = new XygnalHandlers(db, new TestAuthority(actor), clock);
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics", Audience = "Teachers", Problem = "Simulations" };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        await app.Send(new ImportObservationsCommand(actor, new(product.Id, "manual", false, "Physics teachers looking for simulations")));
        Assert.Equal("act", (await db.Opportunities.SingleAsync()).Recommendation);
        var client = Client(_ => throw new InvalidOperationException());
        var scheduler = app.Create<DiscoveryScheduler>(client);
        clock.Value = clock.Value.AddDays(89);
        Assert.False(await scheduler.RunOnceAsync(default));
        clock.Value = clock.Value.AddDays(1);
        Assert.True(await scheduler.RunOnceAsync(default));
        var item = await db.Opportunities.SingleAsync();
        Assert.Equal("investigate", item.Recommendation);
        Assert.Contains("over 90 days old", item.Reason);
        Assert.False(await scheduler.RunOnceAsync(default));
    }

    [PostgresFact]
    public async Task DeadlineExpiresAtMidnightInTheVerifiedTimeZone()
    {
        await using var fixture = await TestDb.PostgresAsync();
        await using var db = fixture.Open();
        var actor = TestDb.Owner();
        var time = new FakeClock { Value = DateTimeOffset.Parse("2026-12-18T14:59:59Z") };
        db.Workspaces.Add(new() { Id = actor.WorkspaceId, ExternalId = actor.ExternalId });
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics" };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        using var app = new XygnalHandlers(db, new TestAuthority(actor), time);
        var client = Client(_ => throw new InvalidOperationException());
        var scheduler = app.Create<DiscoveryScheduler>(client);
        var day = new DateOnly(2026, 12, 18);
        foreach (var zone in new[] { "Asia/Tokyo", "America/Los_Angeles" })
        {
            await app.Send(new ImportObservationsCommand(actor, new(product.Id, "manual", false, zone, Deadline: day)));
            var item = await db.Opportunities.SingleAsync(o => o.Title == zone);
            await app.Send(new ReviewOpportunityCommand(actor, item.Id, new(item.Revision, "verify", "Open", TimeZone: zone,
                Deadline: day, Url: "https://example.org/official")));
        }
        Assert.False(await scheduler.RunOnceAsync(default));
        time.Value = time.Value.AddSeconds(1);
        Assert.True(await scheduler.RunOnceAsync(default));
        Assert.Equal("archive", (await db.Opportunities.SingleAsync(o => o.TimeZone == "Asia/Tokyo")).Recommendation);
        time.Value = DateTimeOffset.Parse("2026-12-19T07:59:59Z");
        await app.Service<Ingestion>().RematchAsync(product, default);
        await db.SaveChangesAsync();
        Assert.False(await scheduler.RunOnceAsync(default));
        Assert.NotEqual("archive", (await db.Opportunities.SingleAsync(o => o.TimeZone == "America/Los_Angeles")).Recommendation);
        time.Value = time.Value.AddSeconds(1);
        Assert.True(await scheduler.RunOnceAsync(default));
        Assert.All(db.Opportunities, o => Assert.Equal("archive", o.Recommendation));
        Assert.False(await scheduler.RunOnceAsync(default));
    }

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body), Headers = { ETag = new("\"test\"") }
    };
}
