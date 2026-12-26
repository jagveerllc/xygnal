using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Application.Discovery;
using Xygnal.Domain.Discovery;

namespace Xygnal.Tests.Discovery;

public sealed class DiscoveryTests : IDisposable
{
    private readonly XygnalDbContext db = TestDb.Create();
    private readonly Actor actor = TestDb.Owner();
    private readonly FakeClock time = new();
    private readonly XygnalHandlers app;
    private readonly Product product;
    private readonly CancellationToken ct = CancellationToken.None;

    public DiscoveryTests()
    {
        app = new XygnalHandlers(db, new TestAuthority(actor), time);
        product = new() { WorkspaceId = actor.WorkspaceId, Name = "Example Lab", Audience = "Physics teachers, Python developers", Problem = "Explain simulations" };
        db.Products.Add(product);
        db.SaveChanges();
    }

    public void Dispose()
    {
        app.Dispose();
        db.Dispose();
    }

    [Fact]
    public async Task CsvPreviewValidatesRowsAndConflictsNeedVerification()
    {
        var csv = new ImportRequest(product.Id, "csv", Data:
            "event,text,url,deadline,key\r\n\"Demo, 2027\",Python,https://example.org/demo,2027-01-01,a\r\n" +
            "Demo,Python,https://example.org/demo,2027-02-01,b\r\nBad,x,javascript:example,2027-01-01,c",
            Mapping: new() { ["title"] = "event" });
        var preview = await app.Send(new ImportObservationsCommand(actor, csv));
        Assert.Equal(2, preview.Created);
        Assert.Equal(4, Assert.Single(preview.Errors).Row);
        Assert.Empty(db.Sources);
        var imported = await app.Send(new ImportObservationsCommand(actor, csv with { Preview = false }));
        Assert.Equal(2, imported.Created);
        var replay = await app.Send(new ImportObservationsCommand(actor, csv with { Preview = false }));
        Assert.Equal(2, replay.Duplicates);
        var opportunity = Assert.Single(db.Opportunities);
        Assert.True(opportunity.Conflict);
        Assert.Null(opportunity.Deadline);
        var verify = new Review(opportunity.Revision, "verify", "Educational submissions only",
            Deadline: new(2027, 2, 1), TimeZone: "Europe/London", Url: "https://example.org/official");
        var confirmed = await app.Send(new ReviewOpportunityCommand(actor, opportunity.Id, verify));
        Assert.Equal(verify.Deadline, confirmed.Deadline);
        Assert.False(confirmed.Conflict);
        Assert.Equal(409, await app.Refused(new ReviewOpportunityCommand(actor, opportunity.Id, verify)));
        var dismissed = await app.Send(new ReviewOpportunityCommand(actor, opportunity.Id, new(confirmed.Revision, "dismiss", "No capacity")));
        await app.Send(new ImportObservationsCommand(actor, csv with { Preview = false }));
        Assert.Equal("dismissed", (await app.Send(new GetOpportunityQuery(actor, opportunity.Id))).Status);
        await app.Send(new ImportObservationsCommand(actor, new(product.Id, "manual", false, "Demo", "https://example.org/demo", "Python",
            new(2027, 3, 1), Key: "a")));
        var changed = await app.Send(new GetOpportunityQuery(actor, opportunity.Id));
        Assert.Equal("new", changed.Status);
        Assert.True(changed.Conflict);
        Assert.True(changed.Revision > dismissed.Revision);
        var signal = Assert.Single(changed.Signals!, s => s.Revision == 2);
        var old = Assert.Single(await app.Send(new ListSignalRevisionsQuery(actor, signal.Id)));
        Assert.Equal("Demo, 2027", old.Title);
        foreach (var key in new[] { "a", "b" })
            await app.Send(new ImportObservationsCommand(actor, new(product.Id, "manual", false, Key: key, Withdrawn: true)));
        Assert.Empty(db.Signals);
        Assert.Empty(db.SignalRevisions);
        Assert.Equal("", opportunity.Title);
        Assert.Empty(db.Reviews);
        Assert.Equal(404, await app.Refused(new GetOpportunityQuery(actor, opportunity.Id)));
    }

    [Fact]
    public async Task OneSignalAnswersWithItsOpportunity()
    {
        var signal = new ImportRequest(product.Id, "manual", Preview: true, "A meetup looks for games", "https://example.org/meetup");
        Assert.Null((await app.Send(new ImportObservationsCommand(actor, signal))).OpportunityId);
        signal = signal with { Preview = false };
        var added = await app.Send(new ImportObservationsCommand(actor, signal));
        var opportunity = Assert.Single(db.Opportunities);
        Assert.Equal(opportunity.Id, added.OpportunityId);
        var again = await app.Send(new ImportObservationsCommand(actor, signal));
        Assert.Equal((1, opportunity.Id), (again.Duplicates, again.OpportunityId));
        var changed = await app.Send(new ImportObservationsCommand(actor, signal with { Text = "They meet in May." }));
        Assert.Equal((1, opportunity.Id), (changed.Updated, changed.OpportunityId));
        // It says nothing about a file with more rows.
        var file = new ImportRequest(product.Id, "csv", Preview: false, Data: "title,url\nOne,https://example.org/1\nTwo,https://example.org/2");
        Assert.Null((await app.Send(new ImportObservationsCommand(actor, file))).OpportunityId);
    }

    [Fact]
    public async Task UnchangedFeedItemsAdvanceTheWatermarkWithoutRevisingTheOpportunity()
    {
        await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", Url: "https://example.org/feed", Authorized: true)));
        var source = await db.Sources.SingleAsync(ct);
        var first = new Observation("Python event", Key: "a", UpdatedAt: time.Value.AddDays(-3));
        async Task<ImportResult> Ingest(Observation row)
        {
            var result = await app.Service<Ingestion>().IngestAsync(product, source, [row], [], false, ct);
            await db.SaveChangesAsync(ct);
            return result;
        }

        Assert.Equal(1, (await Ingest(first)).Created);
        var revision = db.Opportunities.Single().Revision;
        Assert.Equal(1, (await Ingest(first with { UpdatedAt = time.Value })).Duplicates);
        Assert.Equal(1, (await Ingest(first with { Title = "Old", UpdatedAt = time.Value.AddDays(-1) })).Duplicates);
        Assert.Single((await Ingest(first with { Title = "Missing date", UpdatedAt = null })).Errors);
        db.ChangeTracker.Clear();
        Assert.Equal(time.Value, db.Signals.Single().SourceUpdatedAt);
        Assert.Equal(first.Title, db.Signals.Single().Title);
        Assert.Empty(db.SignalRevisions);
        Assert.Equal(revision, db.Opportunities.Single().Revision);
    }

    [Fact]
    public async Task InvalidWithdrawalFlagCannotReplaceAnObservation()
    {
        var request = new ImportRequest(product.Id, "json", false, Data:
            """[{"key":"a","title":"Wrong","withdrawn":"maybe"},{"key":"b","title":"Python","withdrawn":false}]""");
        var result = await app.Send(new ImportObservationsCommand(actor, request));
        Assert.Equal(1, Assert.Single(result.Errors).Row);
        Assert.Equal("Python", Assert.Single(db.Signals).Title);
    }

    [Fact]
    public async Task WorkspaceKeysViewerAndPrivateFiltersRespectBoundaries()
    {
        var denied = TestDb.Owner();
        var body = new ImportRequest(product.Id, "manual", false, "Simulation in Python");
        await app.Send(new ImportObservationsCommand(actor, body));
        var match = Assert.Single(db.Opportunities);
        await app.Refused(new GetOpportunityQuery(denied, match.Id));
        await app.Refused(new ImportObservationsCommand(denied, body));
        await app.Refused(new ConnectSourceCommand(denied, new(product.Id, "directory")));
        denied.WorkspaceId = actor.WorkspaceId;
        denied.Role = "Viewer";
        await app.Send(new SaveViewCommand(actor, new("Private")));
        await app.Send(new SaveViewCommand(actor, new("Everyone", Shared: true, Tab: "signals")));
        var shared = Assert.Single((await app.Send(new ListViewsQuery(denied))).Items);
        Assert.Equal(("Everyone", "signals", false), (shared.Name, shared.Tab, shared.CanDelete));
        Assert.Equal(404, await app.Refused(new DeleteViewCommand(denied, shared.Id)));
        Assert.True((await app.Send(new SaveViewCommand(denied, new("Personal")))).CanDelete);
        Assert.Equal(400, await app.Refused(new SaveViewCommand(denied, new("Elsewhere", Tab: "web"))));
        await app.Refused(new SaveViewCommand(denied, new("Public", Shared: true)));
        var review = new Review(match.Revision, "qualify");
        await app.Refused(new ReviewOpportunityCommand(denied, match.Id, review));
        denied.Role = "Member";
        denied.IsDelegated = true;
        denied.Scopes.Add("read");
        await app.Refused(new ReviewOpportunityCommand(denied, match.Id, review));
        await app.Refused(new ImportObservationsCommand(denied, body));
        denied.Scopes.Add("triage");
        Assert.Equal("qualified", (await app.Send(new ReviewOpportunityCommand(denied, match.Id, review))).Status);
        Assert.Null((await app.Send(new GetOpportunityQuery(denied, match.Id))).History);
        Assert.Equal(1, (await app.Send(new ImportObservationsCommand(denied,
            new(product.Id, "manual", Preview: false, "A meetup looks for speakers")))).Created);
    }

    [Fact]
    public async Task MergesStayMergedAndSourceRemovalPurgesBothSummaries()
    {
        var body = new ImportRequest(product.Id, "json", false, Data: """[{"title":"Workshop"},{"title":"Talk"}]""");
        await app.Send(new ImportObservationsCommand(actor, body));
        var a = db.Opportunities.Single(o => o.Title == "Talk");
        var b = db.Opportunities.Single(o => o.Title == "Workshop");
        await app.Send(new ReviewOpportunityCommand(actor, a.Id, new(a.Revision, "merge", TargetId: b.Id)));
        Assert.Equal(2, (await app.Send(new GetOpportunityQuery(actor, b.Id))).SignalCount);
        await app.Send(new ImportObservationsCommand(actor, body));
        Assert.Single((await app.Send(new ListOpportunitiesQuery(actor, product.Id))).Items);
        var source = Assert.Single((await app.Send(new ListSourcesQuery(actor))).Items);
        await app.Send(new DeleteSourceCommand(actor, source.Id, source.Revision));
        Assert.Empty(db.Sources);
        Assert.Empty(db.Signals);
        Assert.All(db.Opportunities, o => Assert.Empty(o.Title));
        Assert.Empty((await app.Send(new ListOpportunitiesQuery(actor, product.Id))).Items);
    }

    [Fact]
    public async Task ASourceCanBeRenamedKeptLongerAndClosedToAssistants()
    {
        var assistant = TestDb.Owner();
        (assistant.WorkspaceId, assistant.IsDelegated) = (actor.WorkspaceId, true);
        assistant.Scopes.Add("read");
        var added = await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", Url: "https://example.org/feed?q=python",
            Authorized: true, AllowExport: true)));
        await app.Service<Ingestion>().IngestAsync(product, await db.Sources.SingleAsync(ct), [new("Python event")], [], false, ct);
        await db.SaveChangesAsync(ct);
        Assert.Single((await app.Send(new ListOpportunitiesQuery(assistant))).Items);
        var source = Assert.Single((await app.Send(new ListSourcesQuery(actor))).Items);

        time.Value = time.Value.AddDays(10);
        var change = new UpdateSourceCommand(actor, added.Id, new(source.Revision, " Python news ", false, 30));
        var changed = await app.Send(change);
        Assert.Equal(("Python news", false, time.Value.AddDays(30)), (changed.Name, changed.AllowExport, changed.ExpiresAt));
        Assert.Equal(changed.ExpiresAt, (await db.Opportunities.SingleAsync(ct)).ExpiresAt);
        Assert.Empty((await app.Send(new ListOpportunitiesQuery(assistant))).Items);
        Assert.Equal(409, await app.Refused(change));
        Assert.Equal(400, await app.Refused(change with { Input = change.Input with { RetentionDays = 366 } }));
        Assert.Equal(403, await app.Refused(change with { Actor = assistant }));
        Assert.Equal(changed.ExpiresAt, (await app.Send(new UpdateSourceCommand(actor, added.Id, new(changed.Revision, "News", false)))).ExpiresAt);
    }

    [PostgresFact]
    public async Task WorkspacesImportAtTheSameTimeAndOneKeepsToItsLimit()
    {
        await using var fixture = await TestDb.PostgresAsync();
        var people = Enumerable.Range(0, 6).Select(_ => TestDb.Owner()).ToArray();
        var products = people.ToDictionary(owner => owner.WorkspaceId, _ => Guid.NewGuid());
        await using (var setup = fixture.Open())
        {
            foreach (var owner in people)
            {
                setup.Workspaces.Add(new() { Id = owner.WorkspaceId, ExternalId = owner.WorkspaceId.ToString() });
                setup.Products.Add(new()
                {
                    Id = products[owner.WorkspaceId], WorkspaceId = owner.WorkspaceId, Name = "Example Lab",
                    Audience = "Python developers", Problem = "Explain simulations"
                });
            }
            await setup.SaveChangesAsync(ct);
        }
        async Task<int> Connect(Actor owner, string kind, string? url = null)
        {
            await using var context = fixture.Open();
            using var handlers = new XygnalHandlers(context, new TestAuthority(owner), time);
            var command = new ConnectSourceCommand(owner, new(products[owner.WorkspaceId], kind, Url: url, Authorized: true));
            try
            {
                await handlers.Send(command);
                return 200;
            }
            catch (ProblemException problem)
            {
                return problem.Status;
            }
        }
        Assert.All(await Task.WhenAll(people.Select(owner => Connect(owner, "directory"))), status => Assert.Equal(200, status));

        people[0].SetLimit("sources", 2);
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Connect(people[0], "feed", $"https://example.org/{i}")));
        Assert.Single(answers, 200);
        Assert.Equal(3, answers.Count(status => status == 402));
    }

    [PostgresFact]
    public async Task FeedbackEventsThatArriveTogetherAreAllKept()
    {
        await using var fixture = await TestDb.PostgresAsync();
        await using (var setup = fixture.Open())
        {
            setup.Workspaces.Add(new() { Id = actor.WorkspaceId, ExternalId = actor.ExternalId });
            setup.Products.Add(new() { Id = product.Id, WorkspaceId = actor.WorkspaceId, Name = "Example Lab" });
            await setup.SaveChangesAsync(ct);
        }
        var keys = new EphemeralDataProtectionProvider();
        XygnalHandlers Handlers(XygnalDbContext context) => new(context, new TestAuthority(actor), time,
            services => services.AddSingleton<IDataProtectionProvider>(keys));
        await using var admin = fixture.Open();
        using var owner = Handlers(admin);
        var source = await owner.Send(new ConnectSourceCommand(actor, new(product.Id, "feedback", Authorized: true)));

        await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            await using var context = fixture.Open();
            using var sender = Handlers(context);
            await sender.Send(Signed(source, "Same request", $"https://example.org/{i % 2}"));
        }));
        Assert.Equal(8, await admin.Signals.CountAsync(ct));
        Assert.Equal(2, await admin.Opportunities.CountAsync(ct));
        Assert.Equal(8, (await admin.Sources.AsNoTracking().SingleAsync(ct)).ItemCount);

        actor.SetLimit("sources", 0);
        await using var last = fixture.Open();
        using var refused = Handlers(last);
        Assert.Equal(403, await refused.Refused(Signed(source, "Another", null)));
        Assert.Contains("plan", (await admin.Sources.AsNoTracking().SingleAsync(ct)).Message);
        Assert.Equal(401, await refused.Refused(Signed(source, "Another", null)));
    }

    [Theory]
    [InlineData("rotate")]
    [InlineData("pause")]
    [InlineData("expire")]
    public async Task FeedbackThatWasSignedBeforeTheSourceChangedIsRefused(string change)
    {
        // As in PostgreSQL, the event and the change have a context each, and the change comes while Accounts is asked.
        var name = Guid.NewGuid().ToString();
        XygnalDbContext Open() => new(new DbContextOptionsBuilder<XygnalDbContext>().UseInMemoryDatabase(name).Options);
        await using var people = Open();
        people.Products.Add(new() { Id = product.Id, WorkspaceId = actor.WorkspaceId, Name = "Example Lab" });
        await people.SaveChangesAsync(ct);
        var keys = new EphemeralDataProtectionProvider();
        using var owner = new XygnalHandlers(people, new TestAuthority(actor), time, services => services.AddSingleton<IDataProtectionProvider>(keys));
        var source = await owner.Send(new ConnectSourceCommand(actor, new(product.Id, "feedback", Authorized: true)));

        await using var context = Open();
        using var sender = new XygnalHandlers(context, new TestAuthority(actor, () =>
        {
            using var other = Open();
            var row = other.Sources.Single();
            if (change == "rotate") SourceRules.NewSecret(keys, row);
            else if (change == "pause") row.Status = "paused";
            else row.ExpiresAt = time.GetUtcNow();
            other.SaveChanges();
        }), time, services => services.AddSingleton<IDataProtectionProvider>(keys));
        Assert.Equal(401, await sender.Refused(Signed(source, "Python models", null)));
        Assert.False(await people.Signals.AnyAsync(ct));
    }

    private ReceiveFeedbackCommand Signed(SourceView source, string title, string? url)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { eventId = Guid.NewGuid(), title, url });
        var stamp = time.GetUtcNow().ToUnixTimeSeconds();
        return new(actor.WorkspaceId, source.Id, stamp, Convert.ToHexString(HMACSHA256.HashData(Convert.FromHexString(source.Secret!),
            Encoding.UTF8.GetBytes(stamp + ".").Concat(payload).ToArray())), payload);
    }

    [Fact]
    public async Task SignedFeedbackIsPrivateIdempotentAndRevocable()
    {
        var connector = await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feedback", Authorized: true)));
        var payload = Encoding.UTF8.GetBytes($$"""{"eventId":"{{Guid.NewGuid()}}","title":"Python models"}""");
        var stamp = time.GetUtcNow().ToUnixTimeSeconds();
        var signature = Convert.ToHexString(HMACSHA256.HashData(Convert.FromHexString(connector.Secret!),
            Encoding.UTF8.GetBytes(stamp + ".").Concat(payload).ToArray()));
        Task Send(string sig) => app.Send(new ReceiveFeedbackCommand(actor.WorkspaceId, connector.Id, stamp, sig, payload));
        await XygnalHandlers.RefusedAsync(() => Send(new string('0', 64)));
        await Send(signature);
        await Send(signature);
        Assert.Single(db.Signals);
        var key = TestDb.Owner();
        key.WorkspaceId = actor.WorkspaceId;
        key.IsDelegated = true;
        key.Scopes.Add("read");
        Assert.Empty((await app.Send(new ListOpportunitiesQuery(key))).Items);
        Assert.Empty((await app.Send(new ListSourcesQuery(key))).Items);
        var item = Assert.Single((await app.Send(new ListSourcesQuery(actor))).Items);
        Assert.Null(item.Secret);
        await app.Send(new ChangeSourceCommand(actor, connector.Id, "rotate", item.Revision));
        await XygnalHandlers.RefusedAsync(() => Send(signature));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("a secret that this installation can't read anymore")]
    public async Task A_feedback_source_that_lost_its_secret_gets_a_new_one_when_it_is_resumed(string? stored)
    {
        var connector = await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feedback", Authorized: true)));
        async Task<SourceView> ChangeAsync(string operation) =>
            await app.Send(new ChangeSourceCommand(actor, connector.Id, operation, (await db.Sources.SingleAsync()).Revision));
        // Pausing alone keeps the secret that the product's server has.
        await ChangeAsync("pause");
        Assert.Null((await ChangeAsync("resume")).Secret);
        await app.Send(Signed(connector, "Python models", null));

        (await db.Sources.SingleAsync()).ProtectedSecret = stored;
        await db.SaveChangesAsync();
        Assert.Equal(401, await XygnalHandlers.RefusedAsync(() => app.Send(Signed(connector, "Python models", null))));
        await ChangeAsync("pause");
        var resumed = await ChangeAsync("resume");
        Assert.NotNull(resumed.Secret);
        Assert.NotEqual(connector.Secret, resumed.Secret);
        await app.Send(Signed(resumed, "Python examples", null));
        Assert.Equal(2, await db.Signals.CountAsync());
    }
}
