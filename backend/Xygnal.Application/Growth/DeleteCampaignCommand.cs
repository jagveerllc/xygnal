namespace Xygnal.Application.Growth;

/// <summary>
/// Deletes a campaign and its links. Its actions stay with their results, and so does what the product reported about the
/// people who came through the links.
/// </summary>
public sealed record DeleteCampaignCommand(Actor Actor, Guid Id, int Revision) : IRequest;

public sealed class DeleteCampaignCommandHandler(IXygnalDbContext db) : IRequestHandler<DeleteCampaignCommand>
{
    public async Task Handle(DeleteCampaignCommand request, CancellationToken ct)
    {
        var (actor, id, revision) = request;
        GrowthRules.RequireMember(actor);
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var campaign = await db.Campaigns.SingleOrDefaultAsync(c => c.WorkspaceId == actor.WorkspaceId && c.Id == id, ct)
            ?? throw new RuleException(404, "Campaign not found.");
        Rules.Revision(campaign.Revision, revision);
        var actions = db.WorkItems.Where(w => w.WorkspaceId == actor.WorkspaceId && w.CampaignId == id);
        // An approval covers the campaign that the message is part of.
        if (await actions.AnyAsync(w => w.Status == "queued" || w.Status == "dispatching", ct))
            throw new RuleException(409, "A message of this campaign is being sent. Try again in a few minutes.");

        await actions.ExecuteUpdateAsync(set => set.SetProperty(w => w.CampaignId, (Guid?)null), ct);
        var links = db.CampaignLinks.Where(l => l.WorkspaceId == actor.WorkspaceId && l.CampaignId == id).Select(l => (Guid?)l.Id);
        var events = db.ProductEvents.Where(e => e.WorkspaceId == actor.WorkspaceId && e.ProductId == campaign.ProductId);
        await events.Where(e => links.Contains(e.FirstLinkId)).ExecuteUpdateAsync(set => set.SetProperty(e => e.FirstLinkId, (Guid?)null), ct);
        await events.Where(e => links.Contains(e.LastLinkId)).ExecuteUpdateAsync(set => set.SetProperty(e => e.LastLinkId, (Guid?)null), ct);
        // The database cascades to the links. Tracked, what was changed above would go with them.
        db.ChangeTracker.Clear();
        db.Campaigns.Remove(campaign);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
    }
}
