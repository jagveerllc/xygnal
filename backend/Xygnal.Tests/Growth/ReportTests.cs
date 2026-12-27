using Xygnal.Application.Actions;
using Xygnal.Application.Discovery;
using Xygnal.Application.Growth;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;

namespace Xygnal.Tests.Growth;

public sealed class ReportTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task A_report_has_what_was_done_or_answered_in_the_period_and_nothing_private()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var now = DateTimeOffset.UtcNow;
        var (tool, game) = (new Product { WorkspaceId = actor.WorkspaceId, Name = "=Tool" }, new Product { WorkspaceId = actor.WorkspaceId, Name = "Game" });
        var sample = new Product { WorkspaceId = actor.WorkspaceId, Name = "Sample", IsSample = true };
        var letter = new Opportunity { WorkspaceId = actor.WorkspaceId, ProductId = tool.Id, Key = "a", Title = "A letter", Kind = "newsletter", AllowExport = true };
        var post = new Opportunity { WorkspaceId = actor.WorkspaceId, ProductId = tool.Id, Key = "b", Title = "A question", AllowExport = true };
        var secret = new Opportunity { WorkspaceId = actor.WorkspaceId, ProductId = tool.Id, Key = "c", Title = "A private list" };
        db.AddRange(tool, game, sample, letter, post, secret);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);

        async Task<ActionView> DoneAsync(ActionDraft draft, int minutes = 0)
        {
            var action = await app.Send(new SaveActionCommand(actor, null, draft));
            foreach (var step in new[] { "submit", "ready", "complete" })
                action = await app.Send(new DecideActionCommand(actor, action.Id, step, new(action.Revision, Minutes: step == "complete" ? minutes : 0)));
            return action;
        }
        async Task RecordAsync(Guid action, string kind, int count, int minutes = 0, DateTimeOffset? at = null, long cents = 0) =>
            await app.Send(new RecordOutcomeCommand(actor, new(action, kind, count, Guid.NewGuid(), minutes, RevenueCents: cents, OccurredAt: at)));

        var pitch = await DoneAsync(new(tool.Id, "Pitch it", Destination: "https://example.org/pitch", OpportunityId: letter.Id), 40);
        Assert.Equal(40, pitch.Minutes);
        await RecordAsync(pitch.Id, "reply", 2, 5);
        await RecordAsync(pitch.Id, "sale", 1, cents: 1250);
        await RecordAsync(pitch.Id, "signup", 9, at: now.AddDays(-60));
        await DoneAsync(new(tool.Id, "Answer it", OpportunityId: post.Id));
        var quiet = await DoneAsync(new(tool.Id, "Answer the private list", Destination: "https://private.example.org/list", OpportunityId: secret.Id));
        await DoneAsync(new(game.Id, "Print flyers"));
        await DoneAsync(new(sample.Id, "Try it"));
        await app.Send(new SaveActionCommand(actor, null, new(tool.Id, "Still open")));
        // Finished long ago, answered now: it counts for its results, not for its time.
        var earlier = await DoneAsync(new(game.Id, "Give a talk"), 90);
        (await db.WorkItems.SingleAsync(w => w.Id == earlier.Id, Ct)).DoneAt = now.AddDays(-50);
        var contact = new Contact { WorkspaceId = actor.WorkspaceId, ProductId = game.Id, Name = "Grace", Email = "grace@example.org" };
        db.Add(contact);
        db.Add(new WorkItem
        {
            WorkspaceId = actor.WorkspaceId, ProductId = game.Id, ContactId = contact.Id, Title = "Write to Grace", Status = "delivered",
            Channel = "resend", DoneAt = now.AddMinutes(-1)
        });
        db.Add(new ProductEvent { WorkspaceId = actor.WorkspaceId, ProductId = game.Id, EventId = Guid.NewGuid(), Kind = "sale", AmountCents = 900, OccurredAt = now.AddDays(-1) });
        await db.SaveChangesAsync(Ct);
        await RecordAsync(earlier.Id, "accepted", 1);

        var report = await app.Send(new GetReportQuery(actor, null, null, now.AddMinutes(1)));
        Assert.Equal(["An action for a match from a source for internal use", "Answer it", "Give a talk", "Message to a contact", "Pitch it", "Print flyers"], report.Rows.Select(r => r.Title).Order());
        var row = report.Rows.Single(r => r.Title == "Pitch it");
        Assert.Equal(("newsletter", 45L, 1250L, "https://example.org/pitch"), (row.Kind, row.Minutes, row.SalesCents, row.Url));
        Assert.Equal(["reply 2", "sale 1"], row.Results.Select(r => $"{r.Kind} {r.Count}"));
        Assert.Equal("post", report.Rows.Single(r => r.Title == "Answer it").Kind);
        Assert.Null(report.Rows.Single(r => r.Title == "Print flyers").Kind);
        // What a source for internal use only said isn't in what people pass on. They can still open the action.
        var hidden = report.Rows.Single(r => r.ActionId == quiet.Id);
        Assert.Equal(("An action for a match from a source for internal use", null), (hidden.Title, hidden.Url));
        Assert.DoesNotContain("private", ReportFile.Write(report));
        var talk = report.Rows.Single(r => r.Title == "Give a talk");
        Assert.Equal((null, 0L), (talk.DoneAt, talk.Minutes));
        Assert.Equal((game.Id, 900L), (Assert.Single(report.Verified).ProductId, report.Verified[0].SalesCents));

        // A viewer sees that somebody was written to, and can't open it.
        var viewer = new Actor { WorkspaceId = actor.WorkspaceId, UserId = Guid.NewGuid(), Subject = "viewer", Role = "Viewer", Slug = actor.Slug, ExternalId = actor.ExternalId, Plan = actor.Plan };
        Assert.Null((await app.Send(new GetReportQuery(viewer, game.Id, null, now.AddMinutes(1)))).Rows.Single(r => r.Title == "Message to a contact").ActionId);
        Assert.Equal(3, (await app.Send(new GetReportQuery(viewer, game.Id, null, now.AddMinutes(1)))).Rows.Count);

        var lines = ReportFile.Write(report).Split("\r\n");
        Assert.StartsWith("\uFEFFDone,Product,Kind,Action,Link,Minutes,Spend USD,Sales USD,submitted,accepted,declined,reply", lines[0]);
        Assert.Contains(lines, l => l.Contains(",'=Tool,newsletter,Pitch it,https://example.org/pitch,45,0,12.5,0,0,0,2,"));

        Assert.Equal(400, await app.Refused(new GetReportQuery(actor, null, now.AddDays(-400), null)));
        Assert.Equal(400, await app.Refused(new DecideActionCommand(actor, pitch.Id, "complete", new(pitch.Revision, Minutes: -1))));
    }

    [Fact]
    public async Task What_was_done_stays_in_its_month()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var clock = new FakeClock { Value = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero) };
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Tool" };
        db.Add(product);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db, new TestAuthority(actor), clock);
        await app.Send(new ImportObservationsCommand(actor, new(product.Id, "manual", false, "A question")));
        var source = await db.Sources.SingleAsync(Ct);
        var match = await db.Opportunities.SingleAsync(Ct);
        var action = await app.Send(new SaveActionCommand(actor, null, new(product.Id, "Answer it", OpportunityId: match.Id)));
        foreach (var step in new[] { "submit", "ready", "complete" })
            action = await app.Send(new DecideActionCommand(actor, action.Id, step, new(action.Revision)));
        Assert.Equal(clock.Value, (await db.WorkItems.SingleAsync(Ct)).DoneAt);

        // Deleting the source takes the link to its match from the action, weeks later.
        clock.Value = clock.Value.AddDays(20);
        await app.Send(new DeleteSourceCommand(actor, source.Id, source.Revision));
        Assert.Equal(clock.Value, (await db.WorkItems.SingleAsync(Ct)).UpdatedAt);
        Task<Report> InAsync(int month) => app.Send(new GetReportQuery(actor, null, new(2026, month, 1, 0, 0, 0, TimeSpan.Zero), new(2026, month, 30, 0, 0, 0, TimeSpan.Zero)));
        Assert.Single((await InAsync(11)).Rows);
        Assert.Empty((await InAsync(12)).Rows);
    }

    [Fact]
    public async Task The_open_actions_of_a_launch_move_along_with_its_day()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Tool" };
        db.Add(product);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);
        var day = new DateOnly(2030, 5, 20);
        var due = new DateTimeOffset(2030, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var campaign = await app.Send(new CreateCampaignCommand(actor, new(product.Id, "Launch", "Tell people")));
        var pitch = await app.Send(new SaveActionCommand(actor, null, new(product.Id, "Pitch", CampaignId: campaign.Id, DueAt: due)));
        var undated = await app.Send(new SaveActionCommand(actor, null, new(product.Id, "Think", CampaignId: campaign.Id)));
        var done = await app.Send(new SaveActionCommand(actor, null, new(product.Id, "Finished", CampaignId: campaign.Id, DueAt: due)));
        db.WorkItems.Single(w => w.Id == done.Id).Status = "completed";
        var other = await app.Send(new SaveActionCommand(actor, null, new(product.Id, "Unrelated", DueAt: due)));

        campaign = await app.Send(new UpdateCampaignCommand(actor, campaign.Id, new(product.Id, "Launch", "Tell people", campaign.Revision, day)));
        Assert.Equal(due, db.WorkItems.Single(w => w.Id == pitch.Id).DueAt);
        campaign = await app.Send(new UpdateCampaignCommand(actor, campaign.Id, new(product.Id, "Launch", "Tell people", campaign.Revision, day.AddDays(7))));
        Assert.Equal(day.AddDays(7), campaign.LaunchOn);
        var after = db.WorkItems.ToDictionary(w => w.Id);
        Assert.Equal((due.AddDays(7), pitch.Revision + 1), (after[pitch.Id].DueAt!.Value, after[pitch.Id].Revision));
        Assert.Null(after[undated.Id].DueAt);
        Assert.Equal((due, due), (after[done.Id].DueAt!.Value, after[other.Id].DueAt!.Value));
    }

    [Fact]
    public async Task The_workload_counts_what_waits_by_product()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var now = DateTimeOffset.UtcNow;
        var (busy, idle) = (new Product { WorkspaceId = actor.WorkspaceId, Name = "Busy" }, new Product { WorkspaceId = actor.WorkspaceId, Name = "Idle" });
        using var app = new XygnalHandlers(db);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        Opportunity Match(string key, string status, string recommendation, DateOnly? deadline = null) => new()
        {
            WorkspaceId = actor.WorkspaceId, ProductId = busy.Id, Key = key, Title = key, Status = status, Recommendation = recommendation, Deadline = deadline
        };
        db.AddRange(busy, idle, Match("a", "new", "act", today.AddDays(3)), Match("b", "new", "archive"), Match("c", "qualified", "investigate"));
        db.Add(new Opportunity { WorkspaceId = Guid.NewGuid(), ProductId = Guid.NewGuid(), Key = "x", Title = "Someone else's", Recommendation = "act" });
        await db.SaveChangesAsync(Ct);
        await app.Send(new SaveActionCommand(actor, null, new(busy.Id, "Open")));
        Assert.Equal([new Workload(busy.Id, 1, 1, 1, 1)], await app.Send(new ListWorkloadQuery(actor)));
    }
}
