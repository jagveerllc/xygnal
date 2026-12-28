using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Application.Actions;
using Xygnal.Application.Growth;
using Xygnal.Application.Products;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;
using Xygnal.Domain.Identity;
using Xygnal.Infrastructure.Growth;

namespace Xygnal.Tests.Growth;

public sealed class GrowthTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static Product Product(Actor actor) => new() { WorkspaceId = actor.WorkspaceId, Name = "Foxtrot" };

    private static XygnalHandlers App(XygnalDbContext db, IDataProtectionProvider keys) =>
        new(db, configure: services => services.AddSingleton(keys));

    /// <summary>The tracked row, so that a test sees what later requests change.</summary>
    private static async Task<Contact> AddAsync(XygnalHandlers app, Actor actor, ContactRequest input)
    {
        var view = await app.Send(new CreateContactCommand(actor, input));
        return await app.Service<XygnalDbContext>().Contacts.SingleAsync(c => c.Id == view.Id, Ct);
    }

    [Fact]
    public async Task Contacts_are_found_by_text_and_by_the_match_where_they_were_met()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var product = Product(actor);
        var match = new Opportunity { WorkspaceId = actor.WorkspaceId, ProductId = product.Id, Title = "Teachers' day" };
        var elsewhere = new Opportunity { WorkspaceId = actor.WorkspaceId, ProductId = Guid.NewGuid(), Title = "Another product's" };
        db.AddRange(product, match, elsewhere);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);
        var input = new ContactRequest(product.Id, "Grace", "grace@example.org", "Teachers' day", OpportunityId: match.Id);
        Assert.Equal(400, await app.Refused(new CreateContactCommand(actor, input with { OpportunityId = elsewhere.Id })));
        Assert.Equal(404, await app.Refused(new CreateContactCommand(actor, input with { OpportunityId = Guid.NewGuid() })));
        var grace = await app.Send(new CreateContactCommand(actor, input));
        await app.Send(new CreateContactCommand(actor, new(product.Id, "Linus", "linus@example.net", "A referral")));
        await app.Send(new SaveActionCommand(actor, null, new(product.Id, "Give the talk", OpportunityId: match.Id)));

        async Task<string> FoundAsync(string? q = null, Guid? matchId = null) =>
            string.Join(" ", (await app.Send(new ListContactsQuery(actor, OpportunityId: matchId, Q: q))).Items.Select(c => c.Name));
        Assert.Equal("Grace Linus", await FoundAsync());
        Assert.Equal("Grace", await FoundAsync(matchId: match.Id));
        Assert.Equal("Linus", await FoundAsync("EXAMPLE.net"));
        Assert.Equal("Linus", await FoundAsync("referral"));
        Assert.Equal("", await FoundAsync("nobody"));

        var detail = await app.Send(new GetContactQuery(actor, grace.Id));
        Assert.Equal(("Teachers' day", "Give the talk"), (detail.Match, Assert.Single(detail.Actions).Title));
        match.Status = "withdrawn";
        await db.SaveChangesAsync(Ct);
        Assert.Null((await app.Send(new GetContactQuery(actor, grace.Id))).Match);
    }

    [Fact]
    public async Task A_file_of_contacts_keeps_opt_outs_duplicates_and_the_plan()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var product = Product(actor);
        db.Products.Add(product);
        db.EmailSuppressions.AddRange(new[] { "left@example.org", "gone@example.org" }.Select(address => new EmailSuppression
        {
            WorkspaceId = actor.WorkspaceId, ProductId = product.Id, AddressKey = GrowthRules.AddressKey(product.Id, address)
        }));
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);
        await app.Send(new CreateContactCommand(actor, new(product.Id, "Known", "known@example.org", "Before")));
        var file = new ContactImport(product.Id, """
            Full name,email,source,stage,permission
            Grace,grace@example.org,Conference,Evaluating,"Ticked the box, 3 May"
            Linus,linus@example.org,Conference,,
            Known,KNOWN@example.org,Conference,,
            Grace again,Grace@example.org,Conference,,
            Left,left@example.org,Conference,,Said yes
            Gone,gone@example.org,Conference,,
            Nobody,not an address,Conference,,
            Short,row
            """, new() { ["name"] = "Full name" });

        var preview = await app.Send(new ImportContactsCommand(actor, file));
        Assert.Equal((3, 2), (preview.Created, preview.Duplicates));
        Assert.Equal([6, 8, 9], preview.Errors.Select(e => e.Row));
        Assert.Single(await db.Contacts.ToListAsync(Ct));

        actor.SetLimit("contacts", 3);
        Assert.Equal(402, await app.Refused(new ImportContactsCommand(actor, file with { Preview = false })));
        Assert.Single(await db.Contacts.ToListAsync(Ct));
        actor.SetLimit("contacts", 4);
        Assert.Equal(3, (await app.Send(new ImportContactsCommand(actor, file with { Preview = false }))).Created);
        var contacts = await db.Contacts.ToDictionaryAsync(c => c.Name, Ct);
        Assert.Equal(["Gone", "Grace", "Known", "Linus"], contacts.Keys.Order());
        Assert.Equal((true, "evaluating"), (contacts["Grace"].Consent, contacts["Grace"].Stage));
        Assert.Contains("Ticked the box, 3 May", (await app.Send(new GetContactQuery(actor, contacts["Grace"].Id))).History.Select(h => h.Detail));
        Assert.False(contacts["Linus"].Consent || contacts["Gone"].Consent);
        Assert.Equal((0, 5), ((await app.Send(new ImportContactsCommand(actor, file with { Preview = false }))) is var again ? (again.Created, again.Duplicates) : default));

        actor.Role = "Member";
        Assert.Equal(403, await app.Refused(new ImportContactsCommand(actor, file)));
    }

    [Fact]
    public async Task Contact_permission_is_not_a_stage_and_is_limited_to_the_product()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var a = Product(actor);
        var b = Product(actor);
        db.Products.AddRange(a, b);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);
        var input = new ContactRequest(a.Id, "Person", "person@example.org", "Conference registration", "activated");
        var c = await AddAsync(app, actor, input);
        Assert.Null(await ContactConsent.GetAsync(db, actor.WorkspaceId, a.Id, c.Id, Ct));
        var other = await AddAsync(app, actor, input with { ProductId = b.Id });
        Assert.NotEqual(c.AddressKey, other.AddressKey);
        await app.Refused(new CreateContactCommand(actor, input with { Email = "Person@example.org" }));
        await app.Refused(new ChangeConsentCommand(actor, c.Id, new(c.Revision, true, "")));
        var revision = c.Revision;
        await app.Send(new ChangeConsentCommand(actor, c.Id, new(revision, true, "Checked marketing box on registration form")));
        await app.Refused(new UpdateContactCommand(actor, c.Id, new(revision, c.Name, "closed")));
        Assert.NotNull(await ContactConsent.GetAsync(db, actor.WorkspaceId, a.Id, c.Id, Ct));
        Assert.Null(await ContactConsent.GetAsync(db, actor.WorkspaceId, b.Id, c.Id, Ct));
        Assert.Null(await ContactConsent.GetAsync(db, TestDb.Owner().WorkspaceId, a.Id, c.Id, Ct));
        var json = JsonSerializer.Serialize(c);
        Assert.DoesNotContain(c.OptOutToken, json);
        Assert.DoesNotContain(c.AddressKey, json);
        await app.Send(new UpdateContactCommand(actor, c.Id, new(c.Revision, "Person", "closed", Email: "new@example.org")));
        Assert.False(c.Consent);
    }

    [Fact]
    public async Task Opt_out_cancels_queued_email_and_erasure_keeps_only_the_opt_out()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var p = Product(actor);
        db.Products.Add(p);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);
        var input = new ContactRequest(p.Id, "Somebody", "tag@example.org", "Workshop", Consent:true, Proof:"Form on July 17");
        var c = await AddAsync(app, actor, input);
        var task = new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = p.Id, ContactId = c.Id,
            Status = "queued", Channel = "resend", Body = "Private follow-up" };
        db.WorkItems.Add(task);
        await db.SaveChangesAsync(Ct);
        await app.Send(new UnsubscribeCommand(c.OptOutToken));
        await app.Send(new UnsubscribeCommand(c.OptOutToken));
        Assert.False(c.Consent);
        Assert.Equal("canceled", task.Status);
        Assert.Single(db.EmailSuppressions);
        await app.Send(new DeleteContactCommand(actor, c.Id, c.Revision));
        Assert.Empty(db.Contacts);
        Assert.Empty(db.JourneyEntries);
        Assert.Empty(db.WorkChanges);
        Assert.Null(task.ContactId);
        Assert.Empty(task.Body);
        Assert.Single(db.EmailSuppressions);
        await app.Refused(new CreateContactCommand(actor, input));
    }

    [Fact]
    public async Task Provider_suppression_cannot_be_overridden_and_analytics_cannot_access_private_contacts()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var p = Product(actor);
        db.Products.Add(p);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);
        var input = new ContactRequest(p.Id, "Person", "person@example.org", "Opt-in form", Consent:true, Proof:"Ticked on July 17");
        var c = await AddAsync(app, actor, input);
        await ContactConsent.SuppressAsync(db, c, null, "Bounced", permanent: true, DateTimeOffset.UtcNow, Ct);
        var work = new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = p.Id, ContactId = c.Id };
        db.WorkItems.Add(work);
        await db.SaveChangesAsync(Ct);
        await app.Refused(new ChangeConsentCommand(actor, c.Id, new(c.Revision, true, "New consent")));
        await app.Refused(new GetContactQuery(TestDb.Owner(), c.Id));
        actor.IsDelegated = true;
        actor.Scopes = ["read", "outcomes"];
        await app.Refused(new GetContactQuery(actor, c.Id));
        await app.Refused(new RecordOutcomeCommand(actor, new(work.Id, "activation", 1, Guid.NewGuid())));
    }

    [Fact]
    public async Task Manual_results_survive_retry_only_once_and_samples_remain_separate()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var product = Product(actor);
        var sample = Product(actor);
        sample.IsSample = true;
        var work = new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = product.Id };
        var demo = new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = sample.Id };
        db.Products.AddRange(product, sample);
        db.WorkItems.AddRange(work, demo);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);
        var input = new OutcomeRequest(work.Id, "reply", 4, Guid.NewGuid(), 15, 75);
        Assert.False((await app.Send(new RecordOutcomeCommand(actor, input))).Duplicate);
        Assert.True((await app.Send(new RecordOutcomeCommand(actor, input))).Duplicate);
        await app.Refused(new RecordOutcomeCommand(actor, input with { Count = 1 }));
        await app.Send(new RecordOutcomeCommand(actor, input with { ActionId = demo.Id, IdempotencyKey = Guid.NewGuid() }));
        var totals = await app.Send(new GetAnalyticsQuery(actor, null, null, null, null));
        var row = Assert.Single(totals.Rows);
        Assert.Equal(15, row.Minutes);
        Assert.Equal(75, row.SpendCents);
        Assert.Equal(4, Assert.Single(row.Manual).Count);
        Assert.Equal(0, row.VerifiedActivations);
        Assert.Empty((await app.Send(new GetAnalyticsQuery(TestDb.Owner(), null, null, null, null))).Rows);
        Assert.True((await app.Send(new GetAnalyticsQuery(actor, sample.Id, null, null, null))).Sample);
    }

    [Fact]
    public async Task Retention_skips_recent_records_and_keeps_suppression_evidence()
    {
        await using var db = TestDb.Create();
        var owner = TestDb.Owner();
        var p = Product(owner);
        db.Products.Add(p);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);
        var input = new ContactRequest(p.Id, "Person", "first@example.org", "User registration");
        var old = await AddAsync(app, owner, input);
        await app.Send(new UnsubscribeCommand(old.OptOutToken));
        var recent = await AddAsync(app, owner, input with { Email = "recent@example.org" });
        var now = DateTimeOffset.UtcNow;
        old.UpdatedAt = now.AddDays(-31);
        db.ProductEvents.Add(new ProductEvent { WorkspaceId = owner.WorkspaceId, ProductId = p.Id,
            EventId = Guid.NewGuid(), OccurredAt = now.AddDays(-95) });
        await db.SaveChangesAsync(Ct);
        await GrowthRetention.PruneAsync(db, now, new() { ContactRetentionDays = 0, EventRetentionDays = 0 }, Ct);
        Assert.Equal(2, await db.Contacts.CountAsync(Ct));
        Assert.Single(db.ProductEvents);
        await GrowthRetention.PruneAsync(db, now, new() { ContactRetentionDays = 30, EventRetentionDays = 91 }, Ct);
        Assert.Equal(recent.Id, Assert.Single(db.Contacts).Id);
        Assert.Single(db.EmailSuppressions);
        Assert.Empty(db.ProductEvents);
    }

    [Fact]
    public async Task Retention_drops_records_that_nothing_reads_anymore()
    {
        await using var db = TestDb.Create();
        var (workspace, now) = (Guid.NewGuid(), DateTimeOffset.UtcNow);
        foreach (var days in new[] { 1, 31, 91 })
        {
            var at = now.AddDays(-days);
            db.WriteReceipts.Add(new() { WorkspaceId = workspace, UserId = workspace, Key = Guid.NewGuid(), Fingerprint = "", At = at });
            db.DeliveryEvents.Add(new() { WorkspaceId = workspace, ConnectionId = Guid.NewGuid(), MessageId = days.ToString(), At = at });
            db.AiRequests.Add(new() { WorkspaceId = workspace, At = at });
            db.PostJudgementDays.Add(new() { WorkspaceId = workspace, Day = DateOnly.FromDateTime(at.UtcDateTime), Count = 1 });
        }
        await db.SaveChangesAsync(Ct);
        await GrowthRetention.PruneAsync(db, now, new(), Ct);
        Assert.Equal((1, 2), (await db.WriteReceipts.CountAsync(Ct), await db.DeliveryEvents.CountAsync(Ct)));
        Assert.Equal((1, 1), (await db.AiRequests.CountAsync(Ct), await db.PostJudgementDays.CountAsync(Ct)));
    }

    private static Task<EventReceipt> Send(XygnalHandlers app, IssuedKey key, object payload, int delta = 0)
    {
        var timestamp = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + delta).ToString();
        var json = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web);
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(key.Secret),
            Encoding.UTF8.GetBytes(timestamp + "." + json));
        return app.Send(new ReceiveMilestoneCommand(key.Id, timestamp, Convert.ToHexStringLower(signature), Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public async Task Signed_milestones_require_fresh_signatures_active_authority_consent_schema_and_quota()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        actor.SetLimit("events", 1);
        var p = Product(actor);
        db.Products.Add(p);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db, new TestAuthority(actor));
        var key = await app.Send(new IssueEventKeyCommand(actor, new(p.Id)));
        var item = new Milestone(Guid.NewGuid(), "activation", DateTimeOffset.UtcNow.AddDays(-1), true);
        await XygnalHandlers.RefusedAsync(() => Send(app, key, item, -400));
        await XygnalHandlers.RefusedAsync(() => Send(app, key, item with { Consent = false }));
        await XygnalHandlers.RefusedAsync(() => Send(app, key, new { item.EventId, item.Kind, item.OccurredAt, item.Consent, email = "private" }));
        await XygnalHandlers.RefusedAsync(() => Send(app, key with { Secret = "wrong" }, item));
        Assert.False((await Send(app, key, item)).Duplicate);
        Assert.True((await Send(app, key, item)).Duplicate);
        Assert.Equal(409, await XygnalHandlers.RefusedAsync(() => Send(app, key, item with { Kind = "visit" })));
        Assert.Equal(402, await XygnalHandlers.RefusedAsync(() => Send(app, key, item with { EventId = Guid.NewGuid() })));
        Assert.Equal(1, Assert.Single(db.EventUsage).Used);
        actor.Role = "Member";
        await XygnalHandlers.RefusedAsync(() => Send(app, key, item));
        actor.Role = "Owner";
        var rotated = await app.Send(new IssueEventKeyCommand(actor, new(p.Id, key.Revision)));
        await XygnalHandlers.RefusedAsync(() => Send(app, key, item));
        Assert.True((await Send(app, rotated, item)).Duplicate);
        await app.Send(new RevokeEventKeyCommand(actor, rotated.Id, rotated.Revision));
        await XygnalHandlers.RefusedAsync(() => Send(app, rotated, item));
    }

    [Fact]
    public async Task Attribution_distinguishes_touches_and_refunds_follow_the_original_sale()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var p = Product(actor);
        var other = Product(actor);
        db.Products.AddRange(p, other);
        var t = DateTimeOffset.UtcNow.AddHours(-1);
        CampaignLink Link(Guid productId) => new() { WorkspaceId = actor.WorkspaceId,
            ProductId = productId, CampaignId = Guid.NewGuid(), CreatedAt = t.AddDays(-50) };
        var first = Link(p.Id);
        var last = Link(p.Id);
        var outside = Link(other.Id);
        db.CampaignLinks.AddRange(first, last, outside);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db, new TestAuthority(actor));
        var key = await app.Send(new IssueEventKeyCommand(actor, new(p.Id)));
        var visit = new Milestone(Guid.NewGuid(), "activation", t, true, last.Reference, t.AddHours(-1), first.Reference, t.AddHours(-2));
        await Send(app, key, visit);
        await Send(app, key, new Milestone(Guid.NewGuid(), "activation", t, true, first.Reference, t.AddDays(-31)));
        await Send(app, key, new Milestone(Guid.NewGuid(), "activation", t, true, outside.Reference, t.AddDays(-1)));
        var sale = visit with { EventId = Guid.NewGuid(), Kind = "sale", AmountCents = 5000, Currency = "USD" };
        var refund = new Milestone(Guid.NewGuid(), "refund", t.AddMinutes(1), true, AmountCents:3000, Currency:"USD", SaleId:sale.EventId);
        await XygnalHandlers.RefusedAsync(() => Send(app, key, refund));
        await Send(app, key, sale);
        await Send(app, key, refund);
        await XygnalHandlers.RefusedAsync(() => Send(app, key, refund with { EventId = Guid.NewGuid() }));
        var report = await app.Send(new GetAnalyticsQuery(actor, p.Id, null, null, null));
        Assert.Equal(1, report.Rows.Single(r => r.CampaignId == first.CampaignId).FirstTouchActivations);
        Assert.Equal(1, report.Rows.Single(r => r.CampaignId == last.CampaignId).VerifiedActivations);
        Assert.Equal(2000, report.Rows.Single(r => r.CampaignId == last.CampaignId).VerifiedRevenueCents);
        Assert.Equal(2, report.Rows.Single(r => r.Channel == "unknown").UnknownActivations);
    }

    [Fact]
    public async Task Unsubscribe_targets_the_original_address_after_correction_or_erasure()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var p = Product(actor);
        db.Workspaces.Add(new Workspace { Id = actor.WorkspaceId, ExternalId = "ws_team" });
        db.Products.Add(p);
        await db.SaveChangesAsync(Ct);
        var keys = new EphemeralDataProtectionProvider();
        using var app = App(db, keys);
        var input = new ContactRequest(p.Id, "Person", "old@example.org", "Form", Consent: true, Proof: "Checked");
        var c = await AddAsync(app, actor, input);
        var original = c.OptOutToken;
        var oldKey = c.AddressKey;
        Assert.DoesNotContain(input.Email, original);
        await app.Send(new UpdateContactCommand(actor, c.Id, new(c.Revision, "New", "interested", Email: "new@example.org")));
        await app.Send(new ChangeConsentCommand(actor, c.Id, new(c.Revision, true, "New address confirmed")));
        var second = c.OptOutToken;
        Assert.NotEqual(original, second);

        using (var stranger = new XygnalHandlers(db)) await stranger.Send(new UnsubscribeCommand(original));
        await app.Send(new UnsubscribeCommand(original[..^12]));
        Assert.Empty(db.EmailSuppressions);
        using (var restarted = App(db, keys)) await restarted.Send(new UnsubscribeCommand(original));
        await app.Send(new UnsubscribeCommand(original));
        Assert.True(c.Consent);
        Assert.Equal(oldKey, Assert.Single(db.EmailSuppressions).AddressKey);

        await app.Send(new DeleteContactCommand(actor, c.Id, c.Revision));
        await app.Send(new UnsubscribeCommand(second));
        Assert.Equal(2, await db.EmailSuppressions.CountAsync(Ct));
        Assert.DoesNotContain(await db.JourneyEntries.ToListAsync(Ct), j => j.ContactId == c.Id);

        var recreated = await AddAsync(app, actor, input with { Consent = false });
        await app.Send(new ChangeConsentCommand(actor, recreated.Id, new(recreated.Revision, true, "Fresh permission")));
        await app.Send(new UnsubscribeCommand(original));
        Assert.False(recreated.Consent);
    }

    [PostgresFact]
    public async Task An_opt_out_counts_for_every_product_and_outlives_its_own()
    {
        await using var pg = await TestDb.PostgresAsync();
        await using var db = pg.Open();
        var actor = TestDb.Owner();
        var (first, second, third) = (Product(actor), Product(actor), Product(actor));
        (second.Name, third.Name) = ("Tango", "Waltz");
        db.Workspaces.Add(new Workspace { Id = actor.WorkspaceId, ExternalId = "ws_team" });
        db.Products.AddRange(first, second);
        await db.SaveChangesAsync(Ct);
        using var app = App(db, new EphemeralDataProtectionProvider());
        var input = new ContactRequest(first.Id, "Person", "person@example.org", "Form", Consent: true, Proof: "Checked");
        var one = await AddAsync(app, actor, input);
        var two = await AddAsync(app, actor, input with { ProductId = second.Id, Email = "Person@Example.org" });
        var someoneElse = await AddAsync(app, actor, input with { ProductId = second.Id, Email = "else@example.org" });
        db.WorkItems.Add(new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = second.Id, ContactId = two.Id, Status = "queued", Channel = "resend" });
        await db.SaveChangesAsync(Ct);

        await app.Send(new UnsubscribeCommand(one.OptOutToken));
        Assert.Equal((false, false, true), (one.Consent, two.Consent, someoneElse.Consent));
        Assert.Equal("canceled", (await db.WorkItems.SingleAsync(Ct)).Status);
        var optOut = Assert.Single(await db.EmailSuppressions.ToListAsync(Ct));
        Assert.Equal(first.Id, optOut.ProductId);

        await app.Send(new DeleteProductCommand(actor, first.Id, first.Revision));
        db.Products.Add(third);
        await db.SaveChangesAsync(Ct);
        input = input with { ProductId = third.Id };
        Assert.Equal(409, await app.Refused(new CreateContactCommand(actor, input)));
        db.ChangeTracker.Clear();
        var file = await app.Send(new ImportContactsCommand(actor, new(third.Id, "name,email,source,permission\nPerson,PERSON@example.org,Form,Said yes")));
        Assert.Equal((0, 2), (file.Created, Assert.Single(file.Errors).Row));

        // A fresh yes that somebody records counts. After a complaint nothing does.
        var again = await AddAsync(app, actor, input with { Consent = false, Proof = null });
        await app.Send(new ChangeConsentCommand(actor, again.Id, new(again.Revision, true, "Asked for news at the fair")));
        Assert.NotNull(await ContactConsent.GetAsync(db, actor.WorkspaceId, third.Id, again.Id, Ct));
        Assert.Null(await ContactConsent.GetAsync(db, actor.WorkspaceId, second.Id, two.Id, Ct));
        // It is for that product only: nobody brings the others back by adding the person anew, or this one.
        await app.Send(new DeleteContactCommand(actor, two.Id, two.Revision));
        Assert.Equal(409, await app.Refused(new CreateContactCommand(actor, input with { ProductId = second.Id })));
        db.ChangeTracker.Clear();
        // The link in the first product's emails still works, and a no is newer than the yes then.
        await app.Send(new UnsubscribeCommand(one.OptOutToken));
        Assert.Null(await ContactConsent.GetAsync(db, actor.WorkspaceId, third.Id, again.Id, Ct));
        again = await db.Contacts.SingleAsync(c => c.Id == again.Id, Ct);
        Assert.False(again.Consent);
        Assert.Equal("opt-out", (await app.Send(new GetContactQuery(actor, again.Id))).History[0].Kind);
        // Also one of which only the time is known, such as one from before the times were kept.
        await db.Contacts.Where(c => c.Id == again.Id).ExecuteUpdateAsync(set => set.SetProperty(c => c.Consent, true), Ct);
        await db.EmailSuppressions.ExecuteDeleteAsync(Ct);
        db.ChangeTracker.Clear();
        Assert.NotNull(await ContactConsent.GetAsync(db, actor.WorkspaceId, third.Id, again.Id, Ct));
        await db.Database.ExecuteSqlAsync($"""INSERT INTO "EmailSuppressions" ("WorkspaceId", "ProductId", "AddressKey", "Permanent") VALUES ({actor.WorkspaceId}, {first.Id}, {one.AddressKey}, false)""", Ct);
        Assert.Null(await ContactConsent.GetAsync(db, actor.WorkspaceId, third.Id, again.Id, Ct));
        again = await db.Contacts.SingleAsync(c => c.Id == again.Id, Ct);
        await app.Send(new ChangeConsentCommand(actor, again.Id, new(again.Revision, true, "Changed their mind")));
        Assert.NotNull(await ContactConsent.GetAsync(db, actor.WorkspaceId, third.Id, again.Id, Ct));
        await ContactConsent.SuppressAddressAsync(db, actor.WorkspaceId, second.Id, input.Email, DateTimeOffset.UtcNow, Ct);
        await db.SaveChangesAsync(Ct);
        Assert.Null(await ContactConsent.GetAsync(db, actor.WorkspaceId, third.Id, again.Id, Ct));
        Assert.Equal(409, await app.Refused(new ChangeConsentCommand(actor, again.Id, new(again.Revision, true, "Said yes again"))));

        // It goes with the workspace.
        await db.Workspaces.ExecuteDeleteAsync(Ct);
        Assert.Empty(await db.EmailSuppressions.AsNoTracking().ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task Concurrent_delayed_opt_out_is_idempotent_and_prevents_reimport()
    {
        await using var pg = await TestDb.PostgresAsync();
        await using var db = pg.Open();
        var actor = TestDb.Owner();
        var p = Product(actor);
        db.Workspaces.Add(new Workspace { Id = actor.WorkspaceId, ExternalId = "ws_team" });
        db.Products.Add(p);
        await db.SaveChangesAsync(Ct);
        var keys = new EphemeralDataProtectionProvider();
        using var app = App(db, keys);
        var input = new ContactRequest(p.Id, "Person", "old@example.org", "Form", Consent: true, Proof: "Checked");
        var contact = await AddAsync(app, actor, input);
        await app.Send(new DeleteContactCommand(actor, contact.Id, contact.Revision));
        async Task OptOut()
        {
            await using var connection = pg.Open();
            using var app = App(connection, keys);
            await app.Send(new UnsubscribeCommand(contact.OptOutToken));
        }
        await Task.WhenAll(OptOut(), OptOut());
        Assert.Single(await db.EmailSuppressions.ToListAsync(Ct));
        Assert.Equal(409, await app.Refused(new CreateContactCommand(actor, input)));
    }

    [PostgresFact]
    public async Task A_deleted_campaign_leaves_its_actions_and_what_was_reported()
    {
        await using var pg = await TestDb.PostgresAsync();
        await using var db = pg.Open();
        var actor = TestDb.Owner();
        var p = Product(actor);
        p.Url = "https://foxtrot.example.org/";
        db.AddRange(new Workspace { Id = actor.WorkspaceId, ExternalId = "ws_team" }, p);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db, new TestAuthority(actor));
        var campaign = await app.Send(new CreateCampaignCommand(actor, new(p.Id, "Launch", "Tell people")));
        var kept = await app.Send(new CreateCampaignCommand(actor, new(p.Id, "Autumn", "Tell more people")));
        var action = await app.Send(new SaveActionCommand(actor, null, new(p.Id, "Write a post", CampaignId: campaign.Id)));
        var link = await app.Send(new CreateCampaignLinkCommand(actor, new(campaign.Id, action.Id)));
        await app.Send(new CreateCampaignLinkCommand(actor, new(kept.Id)));
        await app.Send(new RecordOutcomeCommand(actor, new(action.Id, "reply", 3, Guid.NewGuid())));
        var key = await app.Send(new IssueEventKeyCommand(actor, new(p.Id)));
        var t = DateTimeOffset.UtcNow;
        var reference = (await db.CampaignLinks.SingleAsync(l => l.Id == link.Id, Ct)).Reference;
        await Send(app, key, new Milestone(Guid.NewGuid(), "signup", t, true, reference, t, reference, t));
        Assert.Equal(link.Id, (await db.ProductEvents.SingleAsync(Ct)).FirstLinkId);

        var delete = new DeleteCampaignCommand(actor, campaign.Id, campaign.Revision);
        Assert.Equal(409, await app.Refused(delete with { Revision = campaign.Revision + 1 }));
        Assert.Equal(404, await app.Refused(delete with { Actor = TestDb.Owner() }));
        await db.WorkItems.ExecuteUpdateAsync(set => set.SetProperty(w => w.Status, "queued"), Ct);
        Assert.Equal(409, await app.Refused(delete));
        await db.WorkItems.ExecuteUpdateAsync(set => set.SetProperty(w => w.Status, "draft"), Ct);
        await app.Send(delete);
        db.ChangeTracker.Clear();
        Assert.Equal(kept.Id, (await db.Campaigns.SingleAsync(Ct)).Id);
        Assert.Equal(kept.Id, (await db.CampaignLinks.SingleAsync(Ct)).CampaignId);
        Assert.Null((await db.WorkItems.SingleAsync(Ct)).CampaignId);
        Assert.Equal(3, (await db.ManualOutcomes.SingleAsync(Ct)).Count);
        var signup = await db.ProductEvents.SingleAsync(Ct);
        Assert.Equal((null, null), (signup.FirstLinkId, signup.LastLinkId));
    }

    [Fact]
    public async Task A_repeated_opt_out_also_clears_newly_scheduled_followups()
    {
        await using var db = TestDb.Create();
        var owner = TestDb.Owner();
        var p = Product(owner);
        db.Products.Add(p);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);
        var c = await AddAsync(app, owner, new(p.Id, "A", "person@example.org", "Form"));
        await app.Send(new UnsubscribeCommand(c.OptOutToken));
        await app.Send(new UpdateContactCommand(owner, c.Id, new(c.Revision, c.Name, c.Stage, FollowUpAt: DateTimeOffset.UtcNow.AddDays(1))));
        await app.Send(new UnsubscribeCommand(c.OptOutToken));
        Assert.Null(c.FollowUpAt);
        Assert.False(c.Consent);
        Assert.Single(db.EmailSuppressions);
    }

    [Fact]
    public async Task Reporting_hides_restricted_action_ids_and_disallows_outcomes_on_hidden_actions()
    {
        await using var db = TestDb.Create();
        var actor = TestDb.Owner();
        var p = Product(actor);
        var source = new Opportunity { WorkspaceId = actor.WorkspaceId, ProductId = p.Id, AllowExport = false };
        var connected = new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = p.Id,
            ConnectionId = Guid.NewGuid(), Channel = "linkedin" };
        var erased = new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = p.Id, Channel = "resend" };
        var restricted = new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = p.Id, OpportunityId = source.Id };
        var visible = new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = p.Id };
        var hidden = new[] { connected, erased, restricted };
        db.Products.Add(p);
        db.Set<Opportunity>().Add(source);
        db.WorkItems.AddRange(connected, erased, restricted, visible);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db);
        foreach (var w in hidden)
            await app.Send(new RecordOutcomeCommand(actor, new(w.Id, "reply", 1, Guid.NewGuid())));
        actor.IsDelegated = true;
        actor.Scopes = ["read", "outcomes"];
        foreach (var w in hidden)
            Assert.Equal(404, await app.Refused(new RecordOutcomeCommand(actor, new(w.Id, "reply", 1, Guid.NewGuid()))));
        await app.Send(new RecordOutcomeCommand(actor, new(visible.Id, "reply", 1, Guid.NewGuid())));
        var report = await app.Send(new GetAnalyticsQuery(actor, p.Id, null, null, null));
        Assert.Equal(visible.Id, Assert.Single(report.Rows, r => r.ActionId.HasValue).ActionId);
        Assert.Equal(4, report.Rows.Sum(r => r.Manual.Sum(m => m.Count)));
    }

    [Fact]
    public async Task Events_require_offsets_and_accept_second_precision_pilot_touches()
    {
        await using var db = TestDb.Create();
        var owner = TestDb.Owner();
        var p = Product(owner);
        var t = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 60);
        var link = new CampaignLink { WorkspaceId = owner.WorkspaceId, ProductId = p.Id,
            CreatedAt = t.AddMilliseconds(250), CampaignId = Guid.NewGuid() };
        db.Products.Add(p);
        db.CampaignLinks.Add(link);
        await db.SaveChangesAsync(Ct);
        using var app = new XygnalHandlers(db, new TestAuthority(owner));
        var key = await app.Send(new IssueEventKeyCommand(owner, new(p.Id)));
        var input = new Milestone(Guid.NewGuid(), "activation", t.AddSeconds(1), true, link.Reference, t);
        var ambiguous = t.ToString("yyyy-MM-ddTHH:mm:ss");
        await XygnalHandlers.RefusedAsync(() => Send(app, key,
            new { input.EventId, input.Kind, occurredAt = ambiguous, input.Consent }));
        await XygnalHandlers.RefusedAsync(() => Send(app, key,
            new { input.EventId, input.Kind, input.OccurredAt, input.Consent, input.Reference, touchedAt = ambiguous }));
        await Send(app, key, input);
        Assert.Equal(link.Id, Assert.Single(db.ProductEvents).LastLinkId);
        var earlier = input with { EventId = Guid.NewGuid(), OccurredAt = t.AddMilliseconds(100) };
        await Send(app, key, earlier);
        Assert.Null(db.ProductEvents.Single(e => e.EventId == earlier.EventId).LastLinkId);
    }
}
