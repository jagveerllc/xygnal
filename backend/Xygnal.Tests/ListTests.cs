using System.Text;
using Microsoft.IdentityModel.Tokens;
using Xygnal.Application.Actions;
using Xygnal.Application.Discovery;
using Xygnal.Application.Growth;
using Xygnal.Application.Products;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Identity;

namespace Xygnal.Tests;

/// <summary>Every list goes on where the last page ended, on the database that it runs on.</summary>
public sealed class ListTests
{
    [PostgresFact]
    public async Task A_page_goes_on_where_the_last_one_ended_whatever_changed_meanwhile()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var db = database.Open();
        var actor = TestDb.Owner();
        var clock = new FakeClock();
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Kestrel" };
        db.AddRange(new Workspace { Id = actor.WorkspaceId, ExternalId = actor.ExternalId }, product);
        // Two of them are due at the same time, and three have no date.
        db.AddRange(new[] { 1, 2, 2, 3, 0, 0, 0 }.Select((day, i) => new WorkItem
        {
            WorkspaceId = actor.WorkspaceId, ProductId = product.Id, Title = $"Task {i}", OpenKey = $"{i}", UpdatedAt = clock.Value.AddMinutes(-i),
            DueAt = day == 0 ? null : clock.Value.AddDays(day)
        }));
        await db.SaveChangesAsync();
        using var app = new XygnalHandlers(db, clock: clock);
        Task<ListPage<ActionView>> PageAsync(string? cursor) => app.Send(new ListActionsQuery(actor, Status: "open", Cursor: cursor, Limit: 2));

        var first = await PageAsync(null);
        Assert.Equal(["Task 0", "Task 1"], first.Items.Select(a => a.Title));
        // The first is finished, and a new one is due before all others.
        await db.WorkItems.Where(w => w.Title == "Task 0").ExecuteUpdateAsync(set => set.SetProperty(w => w.Status, "completed"));
        db.Add(new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = product.Id, Title = "Urgent", OpenKey = "urgent", DueAt = clock.Value });
        await db.SaveChangesAsync();
        var (rest, cursor) = (new List<string>(), first.NextCursor);
        while (cursor != null)
        {
            var page = await PageAsync(cursor);
            rest.AddRange(page.Items.Select(a => a.Title));
            cursor = page.NextCursor;
        }
        Assert.Equal(["Task 2", "Task 3", "Task 4", "Task 5", "Task 6"], rest);
    }

    [PostgresFact]
    public async Task Every_list_can_be_read_page_by_page_and_refuses_a_cursor_that_isnt_its_own()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var db = database.Open();
        var actor = TestDb.Owner();
        var now = DateTimeOffset.UtcNow;
        db.Add(new Workspace { Id = actor.WorkspaceId, ExternalId = actor.ExternalId });
        var products = Enumerable.Range(0, 3).Select(i => new Product { WorkspaceId = actor.WorkspaceId, Name = $"Product {i}", Url = "https://example.org/" }).ToArray();
        db.AddRange(products);
        await db.SaveChangesAsync();
        using var app = new XygnalHandlers(db);
        var product = products[0].Id;
        for (var i = 0; i < 3; i++)
        {
            db.Add(new Opportunity { WorkspaceId = actor.WorkspaceId, ProductId = product, Key = $"{i}", Title = $"Match {i}", Status = "qualified", Score = i, Deadline = i == 0 ? null : new(2099, 1, i) });
            await app.Send(new ConnectSourceCommand(actor, new(product, "feed", $"Feed {i}", $"https://example.org/{i}", true)));
            await app.Send(new CreateContactCommand(actor, new(product, $"Person {i}", $"person{i}@example.org", "Form")));
            await app.Send(new SaveViewCommand(actor, new($"View {i}", product)));
            var campaign = await app.Send(new CreateCampaignCommand(actor, new(product, $"Campaign {i}", "Tell people")));
            var action = await app.Send(new SaveActionCommand(actor, null, new(product, $"Task {i}", CampaignId: campaign.Id)));
            await app.Send(new CreateCampaignLinkCommand(actor, new(campaign.Id, action.Id)));
            await app.Send(new RecordOutcomeCommand(actor, new(action.Id, "reply", 1, Guid.NewGuid())));
        }
        await db.SaveChangesAsync();

        async Task CheckAsync<T>(Func<string?, int, IRequest<ListPage<T>>> list)
        {
            var whole = await app.Send(list(null, 100));
            Assert.Equal((3, null), (whole.Items.Count, whole.NextCursor));
            Assert.Equal(whole.Items, await app.SendAll(cursor => list(cursor, 1)));
            foreach (var wrong in new[] { "no-cursor", "W10", Cursor("[1]"), Cursor("""["\u0000","\u0000","\u0000","\u0000","\u0000"]"""), Cursor("[null,null,null]") })
                Assert.Equal(400, await app.Refused(list(wrong, 1)));
        }
        await CheckAsync((cursor, limit) => new ListProductsQuery(actor, cursor, limit));
        await CheckAsync((cursor, limit) => new ListSourcesQuery(actor, Cursor: cursor, Limit: limit));
        await CheckAsync((cursor, limit) => new ListContactsQuery(actor, Cursor: cursor, Limit: limit));
        await CheckAsync((cursor, limit) => new ListViewsQuery(actor, cursor, limit));
        await CheckAsync((cursor, limit) => new ListCampaignsQuery(actor, Cursor: cursor, Limit: limit));
        await CheckAsync((cursor, limit) => new ListActionsQuery(actor, Cursor: cursor, Limit: limit));
        await CheckAsync((cursor, limit) => new ListActionsQuery(actor, Status: "todo", Cursor: cursor, Limit: limit));
        await CheckAsync((cursor, limit) => new ListCampaignLinksQuery(actor, Cursor: cursor, Limit: limit));
        await CheckAsync((cursor, limit) => new ListOutcomesQuery(actor, Cursor: cursor, Limit: limit));
        foreach (var status in new[] { null, "waiting", "due" })
        {
            var all = (await app.Send(new ListOpportunitiesQuery(actor, Status: status))).Items.Select(o => o.Id);
            var paged = await app.SendAll(cursor => new ListOpportunitiesQuery(actor, Status: status, Cursor: cursor, Limit: 1));
            Assert.Equal(all, paged.Select(o => o.Id));
        }

        static string Cursor(string json) => Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(json));
    }
}
