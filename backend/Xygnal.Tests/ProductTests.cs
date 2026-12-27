using Xygnal.Application.Actions;
using Xygnal.Application.Products;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;
using Xygnal.Domain.Identity;

namespace Xygnal.Tests;

public sealed class ProductTests
{
    private static readonly DateTimeOffset Approved = new(2026, 12, 19, 8, 0, 0, TimeSpan.Zero);

    private static async Task<(Product Product, WorkItem Action)> SeedAsync(XygnalDbContext db, Actor actor, string name)
    {
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = name, Revision = 2 };
        T Owned<T>(T row) where T : class
        {
            db.Add(row);
            return row;
        }
        Owned(product);
        var (ws, id) = (actor.WorkspaceId, product.Id);
        var source = Owned(new Source { WorkspaceId = ws, ProductId = id, Key = "feed", Kind = "feed", Name = "Feed" });
        var opportunity = Owned(new Opportunity { WorkspaceId = ws, ProductId = id, Key = "jam", Title = "Jam" });
        Owned(new Signal { WorkspaceId = ws, ProductId = id, SourceId = source.Id, OpportunityId = opportunity.Id, Key = "jam" });
        Owned(new ReviewEvent { WorkspaceId = ws, OpportunityId = opportunity.Id, By = actor.UserId, Decision = "qualify" });
        var campaign = Owned(new Campaign { WorkspaceId = ws, ProductId = id, Name = "Launch" });
        var contact = Owned(new Contact { WorkspaceId = ws, ProductId = id, Name = "Person", AddressKey = "key", OptOutToken = name });
        Owned(new JourneyEntry { WorkspaceId = ws, ProductId = id, ContactId = contact.Id, Kind = "created", Detail = "Form" });
        Owned(new EmailSuppression { WorkspaceId = ws, ProductId = id, AddressKey = "other" });
        var channel = Owned(new ChannelGrant { WorkspaceId = ws, ProductId = id, CreatedBy = actor.UserId, Channel = "resend" });
        var action = Owned(new WorkItem
        {
            WorkspaceId = ws, ProductId = id, OpportunityId = opportunity.Id, CampaignId = campaign.Id, ContactId = contact.Id,
            ConnectionId = channel.Id, CreatedBy = actor.UserId, Title = "Write", Status = "queued", OpenKey = "write"
        });
        db.WorkChanges.Add(new WorkChange { WorkspaceId = ws, WorkItemId = action.Id, Revision = 0, Status = "queued" });
        Owned(new Delivery { WorkspaceId = ws, WorkItemId = action.Id, ApproverId = actor.UserId, ApprovedAt = Approved, Slot = 1 });
        Owned(new CampaignLink { WorkspaceId = ws, ProductId = id, CampaignId = campaign.Id, ActionId = action.Id, Reference = name });
        await db.SaveChangesAsync();
        return (product, action);
    }

    private static async Task<int> CountAsync(XygnalDbContext db)
    {
        db.ChangeTracker.Clear();
        return await db.Products.CountAsync() + await db.Sources.CountAsync() + await db.Opportunities.CountAsync() +
            await db.Signals.CountAsync() + await db.Campaigns.CountAsync() + await db.Contacts.CountAsync() +
            await db.JourneyEntries.CountAsync() + await db.EmailSuppressions.CountAsync() + await db.ChannelGrants.CountAsync() +
            await db.WorkItems.CountAsync() + await db.WorkChanges.CountAsync() + await db.Deliveries.CountAsync() +
            await db.CampaignLinks.CountAsync() + await db.Set<ReviewEvent>().CountAsync();
    }

    [PostgresFact]
    public async Task Deleting_a_product_takes_everything_under_it_but_its_opt_outs_and_nothing_else()
    {
        await using var pg = await TestDb.PostgresAsync();
        await using var db = pg.Open();
        using var app = new XygnalHandlers(db);
        var actor = TestDb.Owner();
        db.Workspaces.Add(new Workspace { Id = actor.WorkspaceId, ExternalId = "ws_team" });
        db.MessageCounters.Add(new MessageCounter { WorkspaceId = actor.WorkspaceId, Month = DeliveryRules.Month(Approved), Count = 3 });
        await SeedAsync(db, actor, "Kept");
        var kept = await CountAsync(db);
        var (product, _) = await SeedAsync(db, actor, "Gone");
        Assert.Equal(2 * kept, await CountAsync(db));

        await app.Send(new DeleteProductCommand(actor, product.Id, 2));
        // Who opted out of emails stays opted out, whatever is deleted.
        Assert.Equal(kept + 1, await CountAsync(db));
        Assert.Contains(await db.EmailSuppressions.ToListAsync(), s => s.ProductId == product.Id);
        Assert.Equal("Kept", (await db.Products.SingleAsync()).Name);
        // Only the message that was still waiting gives its place in the month back.
        Assert.Equal(2, (await db.MessageCounters.SingleAsync()).Count);
    }

    [PostgresFact]
    public async Task A_message_on_its_way_out_keeps_the_product()
    {
        await using var pg = await TestDb.PostgresAsync();
        await using var db = pg.Open();
        using var app = new XygnalHandlers(db);
        var actor = TestDb.Owner();
        db.Workspaces.Add(new Workspace { Id = actor.WorkspaceId, ExternalId = "ws_team" });
        var (product, sending) = await SeedAsync(db, actor, "Busy");
        sending.Status = "dispatching";
        var queued = new WorkItem { WorkspaceId = actor.WorkspaceId, ProductId = product.Id, Title = "Next", Status = "queued" };
        db.Add(queued);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal(409, await app.Refused(new DeleteProductCommand(actor, product.Id, 2)));
        await using var after = pg.Open();
        Assert.Equal(["dispatching", "queued"], (await after.WorkItems.Select(w => w.Status).ToListAsync()).Order());
        Assert.Single(await after.Products.ToListAsync());
    }

    [Fact]
    public async Task Only_admins_delete_their_own_current_products()
    {
        using var db = TestDb.Create();
        using var app = new XygnalHandlers(db);
        var actor = TestDb.Owner();
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Mine", Revision = 4 };
        var sample = new Product { WorkspaceId = actor.WorkspaceId, Name = "Sample", IsSample = true };
        db.AddRange(product, sample);
        await db.SaveChangesAsync();
        Task<int> Refused(Actor by, Guid id, int revision) => app.Refused(new DeleteProductCommand(by, id, revision));

        Assert.Equal(404, await Refused(TestDb.Owner(), product.Id, 4));
        Assert.Equal(409, await Refused(actor, product.Id, 3));
        Assert.Equal(409, await Refused(actor, sample.Id, sample.Revision));
        actor.Role = "Member";
        Assert.Equal(403, await Refused(actor, product.Id, 4));
        actor.Role = "Owner";
        actor.IsDelegated = true;
        Assert.Equal(403, await Refused(actor, product.Id, 4));
        actor.IsDelegated = false;
        await app.Send(new DeleteProductCommand(actor, product.Id, 4));
        Assert.True((await db.Products.SingleAsync()).IsSample);
    }
}
