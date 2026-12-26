using Xygnal.Application.Actions;
using Xygnal.Application.Discovery;
using Xygnal.Application.Growth;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;
using Xygnal.Domain.Identity;

namespace Xygnal.Tests.Actions;

/// <summary>From a qualified opportunity through its action to the result.</summary>
public sealed class ProgressTests
{
    private readonly FakeClock clock = new();
    private readonly Actor actor = TestDb.Owner();

    [PostgresFact]
    public async Task Today_shows_what_waits_for_an_action_and_what_is_due()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var db = database.Open();
        var today = DateOnly.FromDateTime(clock.Value.UtcDateTime);
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Kestrel" };
        Opportunity Add(string title, string status, int? due, params string[] actions)
        {
            var o = new Opportunity
            {
                WorkspaceId = actor.WorkspaceId, ProductId = product.Id, Key = title, Title = title, Status = status,
                Recommendation = "act",
                Deadline = due == null ? null : today.AddDays(due.Value)
            };
            db.Add(o);
            db.AddRange(actions.Select(s => new WorkItem
                { WorkspaceId = actor.WorkspaceId, ProductId = product.Id, OpportunityId = o.Id, Title = title, Status = s }));
            return o;
        }
        db.Add(new Workspace { Id = actor.WorkspaceId, ExternalId = actor.ExternalId });
        db.Add(product);
        Add("Nothing yet", "qualified", null);
        Add("Stopped", "qualified", 14, "canceled", "failed");
        Add("Planned", "qualified", 3, "draft");
        Add("Done", "qualified", 2, "completed");
        Add("Partly", "qualified", 20, "completed", "ready");
        Add("Missed", "qualified", -1);
        Add("Missed with a draft", "qualified", -7, "draft");
        Add("Long ago", "qualified", -8);
        Add("New", "new", 0);
        Add("New and far", "new", 15);
        Add("Dismissed", "dismissed", 1);
        await db.SaveChangesAsync();
        using var app = new XygnalHandlers(db, clock: clock);
        async Task<string[]> List(string status) =>
            [.. (await app.Send(new ListOpportunitiesQuery(actor, Status: status))).Items.Select(o => o.Title)];

        Assert.Equal(["Missed", "Nothing yet", "Stopped"], (await List("waiting")).Order());
        Assert.Equal(["New", "Planned", "Stopped"], await List("due"));
        var progress = (await app.Send(new ListOpportunitiesQuery(actor))).Items.ToDictionary(o => o.Title, o => o.Progress);
        Assert.Equal(new Dictionary<string, string?>
        {
            ["Nothing yet"] = null, ["Stopped"] = null, ["Planned"] = "planned", ["Done"] = "done", ["Partly"] = "planned",
            ["Missed"] = "missed", ["Missed with a draft"] = "missed", ["Long ago"] = "missed", ["New"] = null,
            ["New and far"] = null, ["Dismissed"] = null
        }, progress);
    }

    [PostgresFact]
    public async Task What_is_due_stays_on_the_list_however_much_was_finished_since()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var db = database.Open();
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Kestrel" };
        var campaign = new Campaign { WorkspaceId = actor.WorkspaceId, ProductId = product.Id, Name = "Launch" };
        Account Person(string name) => new() { Id = name == "me" ? actor.UserId : Guid.NewGuid(), Sub = name, Name = name };
        var (me, colleague, former) = (Person("me"), Person("colleague"), Person("former"));
        Membership In(Account person) => new() { WorkspaceId = actor.WorkspaceId, UserId = person.Id, Role = "Member" };
        db.AddRange(new Workspace { Id = actor.WorkspaceId, ExternalId = actor.ExternalId }, product, campaign, me, colleague, former, In(me), In(colleague));
        void Add(string title, string status, int? days = null, Guid? owner = null, Guid? campaignId = null) => db.Add(new WorkItem
        {
            WorkspaceId = actor.WorkspaceId, ProductId = product.Id, Title = title, Status = status, OwnerId = owner, CampaignId = campaignId,
            DueAt = days == null ? null : clock.Value.AddDays(days.Value), UpdatedAt = clock.Value.AddDays(-30),
            OpenKey = WorkItem.Done.Contains(status) || WorkItem.Stopped.Contains(status) ? null : title
        });
        Add("Later", "draft", 9);
        Add("Whenever", "ready", owner: me.Id);
        Add("Overdue", "review", -20, campaignId: campaign.Id);
        Add("A colleague's", "draft", -1, colleague.Id);
        Add("Left behind", "draft", 1, former.Id);
        Add("Dropped", "canceled", campaignId: campaign.Id);
        for (var i = 0; i < 105; i++) Add($"Done {i}", "completed", 0);
        await db.SaveChangesAsync();
        await db.WorkItems.Where(w => w.Status == "completed").ExecuteUpdateAsync(set => set.SetProperty(w => w.UpdatedAt, clock.Value));
        using var app = new XygnalHandlers(db, clock: clock);
        async Task<string[]> List(ListActionsQuery query) => [.. (await app.Send(query)).Items.Select(a => a.Title)];

        // What somebody left when they went is everybody's.
        Assert.Equal(["Overdue", "Left behind", "Later", "Whenever"], await List(new(actor, Status: "todo")));
        Assert.Equal(["Overdue", "A colleague's", "Left behind", "Later", "Whenever"], await List(new(actor, Status: "open")));
        Assert.Equal(["Whenever"], await List(new(actor, Mine: true)));
        Assert.Equal(["Overdue"], await List(new(actor, CampaignId: campaign.Id, Status: "open")));
        Assert.Equal(["Dropped"], await List(new(actor, CampaignId: campaign.Id, Status: "closed")));
        Assert.Equal(400, await app.Refused(new ListActionsQuery(actor, Status: "late")));
    }

    [Fact]
    public async Task What_was_done_by_hand_can_be_recorded_after_its_match_closed()
    {
        await using var db = TestDb.Create();
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Kestrel" };
        var match = new Opportunity { WorkspaceId = actor.WorkspaceId, ProductId = product.Id, Key = "talks", Title = "Call for talks", Status = "qualified" };
        db.AddRange(product, match);
        await db.SaveChangesAsync();
        using var app = new XygnalHandlers(db, clock: clock);
        var draft = new ActionDraft(product.Id, "Propose a talk", OpportunityId: match.Id);
        var action = await app.Send(new SaveActionCommand(actor, null, draft));
        var again = await Assert.ThrowsAsync<ProblemException>(() => app.Send(new SaveActionCommand(actor, null, draft)));
        Assert.Equal(("action-exists", 409), (again.Code, again.Status));

        (match.Status, match.Deadline) = ("dismissed", DateOnly.FromDateTime(clock.Value.UtcDateTime).AddDays(-1));
        await db.SaveChangesAsync();
        action = await app.Send(new SaveActionCommand(actor, action.Id, draft with { Body = "What it is about", Revision = action.Revision }));
        foreach (var step in new[] { "submit", "ready", "complete" })
            action = await app.Send(new DecideActionCommand(actor, action.Id, step, new(action.Revision)));
        Assert.Equal("completed", action.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_step_finishes_an_action_only_where_nobody_else_could_review_it(bool personal)
    {
        await using var db = TestDb.Create();
        actor.IsPersonal = personal;
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Kestrel" };
        db.Add(product);
        await db.SaveChangesAsync();
        using var app = new XygnalHandlers(db, clock: clock);
        var draft = await app.Send(new SaveActionCommand(actor, null, new(product.Id, "Answer the question")));
        var finish = new DecideActionCommand(actor, draft.Id, "complete", new(draft.Revision, " "));
        if (!personal)
        {
            Assert.Equal(409, await app.Refused(finish));
            return;
        }
        var done = await app.Send(finish);
        Assert.Equal(("completed", null), (done.Status, done.Evidence));
        Assert.Equal(409, await app.Refused(finish with { Input = new(done.Revision) }));
    }

    [PostgresFact]
    public async Task A_corrected_result_counts_once_and_keeps_what_it_said()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var db = database.Open();
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Kestrel" };
        var sample = new Product { WorkspaceId = actor.WorkspaceId, Name = "Sample", IsSample = true };
        WorkItem Work(Product p) => new() { WorkspaceId = actor.WorkspaceId, ProductId = p.Id, Title = "Answer", Status = "completed" };
        var (work, other) = (Work(product), Work(sample));
        db.AddRange(new Workspace { Id = actor.WorkspaceId, ExternalId = actor.ExternalId }, product, sample, work, other);
        await db.SaveChangesAsync();
        using var app = new XygnalHandlers(db, clock: clock);
        Task<OutcomeReceipt> Record(OutcomeRequest request) => app.Send(new RecordOutcomeCommand(actor, request));
        async Task<long> Replies() => (await app.Send(new GetAnalyticsQuery(actor))).Rows.SelectMany(r => r.Manual).Sum(m => m.Count);

        var first = new OutcomeRequest(work.Id, "reply", 30, Guid.NewGuid(), OccurredAt: clock.Value.AddDays(-2), Note: " Two asked for a demo. ");
        await Record(first);
        await Record(new(other.Id, "reply", 9, Guid.NewGuid()));
        var second = first with { Count = 3, IdempotencyKey = Guid.NewGuid(), Replaces = first.IdempotencyKey };
        await Record(second);
        Assert.True((await Record(second)).Duplicate);
        Assert.Equal(409, await app.Refused(new RecordOutcomeCommand(actor, second with { IdempotencyKey = Guid.NewGuid() })));
        Assert.Equal(3, await Replies());

        var rows = (await app.Send(new ListOutcomesQuery(actor))).Items;
        Assert.Equal([(second.IdempotencyKey, null), (first.IdempotencyKey, second.IdempotencyKey)],
            rows.OrderBy(r => r.Count).Select(r => (r.Id, r.ReplacedBy)));
        Assert.All(rows, r => Assert.Equal(("Answer", "Two asked for a demo."), (r.Action, r.Note)));
        Assert.Single((await app.Send(new ListOutcomesQuery(actor, ActionId: other.Id))).Items);
        Assert.Empty((await app.Send(new ListOutcomesQuery(actor, From: clock.Value.AddDays(-1)))).Items);
        Assert.Empty((await app.Send(new ListOutcomesQuery(TestDb.Owner(), ActionId: work.Id))).Items);

        await app.Send(new RemoveOutcomeCommand(actor, second.IdempotencyKey));
        Assert.Equal(409, await app.Refused(new RemoveOutcomeCommand(actor, second.IdempotencyKey)));
        Assert.Equal(0, await Replies());
        Assert.Equal(2, (await app.Send(new ListOutcomesQuery(actor, product.Id))).Items.Count(r => r.ReplacedAt != null));

        (actor.IsDelegated, actor.Scopes) = (true, ["read", "outcomes"]);
        var third = new OutcomeRequest(work.Id, "reply", 1, Guid.NewGuid());
        await Record(third);
        Assert.Equal(403, await app.Refused(new RemoveOutcomeCommand(actor, third.IdempotencyKey)));
        Assert.Equal(403, await app.Refused(new RecordOutcomeCommand(actor,
            third with { IdempotencyKey = Guid.NewGuid(), Replaces = third.IdempotencyKey })));
    }
}
