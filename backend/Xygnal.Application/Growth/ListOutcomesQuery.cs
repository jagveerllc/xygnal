using Xygnal.Application.Actions;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>What people reported for the actions of a product, campaign or opportunity, with what was corrected or removed.</summary>
public sealed record ListOutcomesQuery(Actor Actor, Guid? ProductId = null, Guid? CampaignId = null, Guid? OpportunityId = null,
    Guid? ActionId = null, DateTimeOffset? From = null, string? Cursor = null, int? Limit = null) : IRequest<ListPage<OutcomeView>>;

public sealed class ListOutcomesQueryHandler(IXygnalDbContext db, TimeProvider clock)
    : IRequestHandler<ListOutcomesQuery, ListPage<OutcomeView>>
{
    private static readonly ListOrder<ManualOutcome> Newest = ListOrder<ManualOutcome>.ByDescending(o => o.OccurredAt)
        .ThenByDescending(o => o.CreatedAt).ThenBy(o => o.IdempotencyKey);

    public async Task<ListPage<OutcomeView>> Handle(ListOutcomesQuery request, CancellationToken ct)
    {
        var (actor, productId, campaignId, opportunityId, actionId, from, cursor, limit) = request;
        Rules.Require(actor.Allows("read"), "Read access required.");
        var actions = ActionAccess.Visible(db, actor, clock.GetUtcNow());
        if (productId != null) actions = actions.Where(a => a.ProductId == productId);
        if (campaignId != null) actions = actions.Where(a => a.CampaignId == campaignId);
        if (opportunityId != null) actions = actions.Where(a => a.OpportunityId == opportunityId);
        if (actionId != null) actions = actions.Where(a => a.Id == actionId);
        // As in the report, samples only show when they are chosen.
        if ((productId ?? campaignId ?? opportunityId ?? actionId) == null)
            actions = actions.Where(a => db.Products.Any(p => p.Id == a.ProductId && !p.IsSample));
        var since = from?.ToUniversalTime();
        var page = await Newest.PageAsync(db.ManualOutcomes.AsNoTracking().Where(o => o.WorkspaceId == actor.WorkspaceId
            && (since == null || o.OccurredAt >= since) && actions.Any(a => a.Id == o.ActionId)), cursor, limit, ct);
        var ids = page.Items.Select(o => o.ActionId).Distinct().ToArray();
        var titles = await actions.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Title, ct);
        return page.Select(o => new OutcomeView(o.IdempotencyKey, o.ActionId, titles.GetValueOrDefault(o.ActionId, ""), o.Kind, o.Count,
            o.OccurredAt, o.Note, o.Minutes, o.SpendCents, o.RevenueCents, o.CreatedAt, o.ReplacedAt, o.ReplacedBy));
    }
}
