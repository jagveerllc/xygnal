using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Actions;

/// <summary>What must hold for an action to be sent. Checked for the draft, its approval and again before dispatch.</summary>
public static class DeliveryRules
{
    /// <summary>The opportunity behind the action while it may be used, or null without one.</summary>
    public static async Task<Opportunity?> EvidenceAsync(IXygnalDbContext db, WorkItem action, DateTimeOffset now, bool export,
        CancellationToken ct)
    {
        if (action.OpportunityId == null) return null;
        var opportunity = await db.Opportunities.AsNoTracking().SingleOrDefaultAsync(o => o.WorkspaceId == action.WorkspaceId
            && o.ProductId == action.ProductId && o.Id == action.OpportunityId, ct);
        if (opportunity == null || opportunity.ExpiresAt <= now || export && !opportunity.AllowExport ||
            opportunity.Status is "withdrawn" or "merged" or "closed" or "dismissed")
            throw new RuleException(409, "This opportunity is unavailable or its evidence cannot be used here.");
        return opportunity;
    }

    public static async Task<ChannelGrant> GrantAsync(IXygnalDbContext db, WorkItem action, DateTimeOffset now, CancellationToken ct)
    {
        var grant = await db.ChannelGrants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == action.ConnectionId
            && g.WorkspaceId == action.WorkspaceId && g.ProductId == action.ProductId && g.Channel == action.Channel, ct);
        if (grant == null || grant.RevokedAt != null || !grant.CanPublish || grant.ExpiresAt <= now ||
            action.Audience == "team" && !grant.IsTeam)
            throw new RuleException(409, "The account cannot publish to that audience. Review Connections.");
        return grant;
    }

    public static async Task<byte[]> ImageAsync(IXygnalDbContext db, WorkItem action, CancellationToken ct)
    {
        var jpeg = await db.ActionMedia.Where(m => m.WorkspaceId == action.WorkspaceId && m.WorkItemId == action.Id)
            .Select(m => m.Jpeg).SingleOrDefaultAsync(ct);
        if (jpeg == null || Hashing.Sha256(jpeg) != action.ImageDigest)
            throw new RuleException(404, "Image not available.");
        return jpeg;
    }

    /// <summary>
    /// Gives back the places in the month's limit that approved messages took, when they are canceled before they went to
    /// the provider. Call it in a workspace write.
    /// </summary>
    public static async Task ReturnPlacesAsync(IXygnalDbContext db, Guid workspaceId, IReadOnlyCollection<Guid> actions, CancellationToken ct)
    {
        if (actions.Count == 0) return;
        var approved = await db.Deliveries.Where(d => d.WorkspaceId == workspaceId && actions.Contains(d.WorkItemId))
            .Select(d => d.ApprovedAt).ToListAsync(ct);
        foreach (var month in approved.GroupBy(Month))
        {
            var counter = await db.MessageCounters.SingleAsync(c => c.WorkspaceId == workspaceId && c.Month == month.Key, ct);
            counter.Count -= month.Count();
        }
    }

    public static int Month(DateTimeOffset now) => now.UtcDateTime.Year * 100 + now.UtcDateTime.Month;

    /// <summary>Who may approve delivery number <paramref name="slot"/> of the month.</summary>
    public static void RequireApprover(Actor? actor, Guid workspaceId, int slot)
    {
        if (actor == null || actor.WorkspaceId != workspaceId || !actor.IsAdmin || actor.IsDelegated)
            throw new RuleException(403, "A signed-in admin must approve each delivery.");
        actor.RequireRoom("messages", slot - 1);
    }
}
