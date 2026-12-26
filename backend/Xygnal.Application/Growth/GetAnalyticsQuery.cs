using Xygnal.Application.Actions;

namespace Xygnal.Application.Growth;

/// <summary>Reported results and verified events by campaign, action and channel. The last 30 days by default.</summary>
public sealed record GetAnalyticsQuery(Actor Actor, Guid? ProductId = null, Guid? CampaignId = null,
    DateTimeOffset? From = null, DateTimeOffset? To = null) : IRequest<Analytics>;

public sealed class GetAnalyticsQueryHandler(IXygnalDbContext db, TimeProvider clock) : IRequestHandler<GetAnalyticsQuery, Analytics>
{
    private readonly record struct Bucket(Guid ProductId, Guid? CampaignId, Guid? ActionId, string Channel);
    private sealed class Metric
    {
        internal long Minutes, Spend, ManualRevenue, Revenue, Visits, Activations, First, Signups, Unknown;
        internal Dictionary<string, long> Manual { get; } = [];
    }

    public async Task<Analytics> Handle(GetAnalyticsQuery request, CancellationToken ct)
    {
        var (actor, productId, campaignId, from, to) = request;
        Rules.Require(actor.Allows("read"), "Read permission is required.");
        var now = clock.GetUtcNow();
        var (start, end) = GrowthRules.Period(from, to, now);

        var workspace = actor.WorkspaceId;
        var products = await db.Products.Where(p => p.WorkspaceId == workspace &&
                (productId == null ? !p.IsSample : p.Id == productId))
            .Select(p => new { p.Id, p.IsSample }).ToArrayAsync(ct);
        var ids = products.Select(p => p.Id).ToArray();
        var visible = ActionAccess.Visible(db, actor, now);
        var actions = await db.WorkItems.Where(a => a.WorkspaceId == workspace && ids.Contains(a.ProductId))
            .Select(a => new { a.Id, a.ProductId, a.CampaignId, a.Channel, Visible = visible.Any(v => v.Id == a.Id) })
            .ToDictionaryAsync(a => a.Id, ct);

        var metrics = new Dictionary<Bucket, Metric>();
        Metric? For(Guid product, Guid? campaign, Guid? actionId, string channel)
        {
            if (campaignId != null && campaignId != campaign) return null;
            if (actionId is Guid id && actions.TryGetValue(id, out var action))
            {
                channel = action.Channel;
                // Preserve anonymous campaign totals without disclosing hidden action IDs.
                if (!action.Visible) actionId = null;
            }
            var bucket = new Bucket(product, campaign, actionId, channel);
            if (!metrics.TryGetValue(bucket, out var metric)) metrics[bucket] = metric = new Metric();
            return metric;
        }

        var manual = await db.ManualOutcomes
            .Where(o => o.WorkspaceId == workspace && ids.Contains(o.ProductId) && o.OccurredAt >= start && o.OccurredAt < end
                && o.ReplacedAt == null)
            .GroupBy(o => new { o.ProductId, o.ActionId, o.Kind })
            .Select(g => new { g.Key, Minutes = g.Sum(o => (long)o.Minutes), Count = g.Sum(o => (long)o.Count),
                Spend = g.Sum(o => o.SpendCents), Revenue = g.Sum(o => o.RevenueCents) }).ToListAsync(ct);
        foreach (var result in manual)
        {
            if (!actions.TryGetValue(result.Key.ActionId, out var action)) continue;
            var row = For(action.ProductId, action.CampaignId, action.Id, action.Channel);
            if (row == null) continue;
            row.Minutes += result.Minutes;
            row.Spend += result.Spend;
            row.ManualRevenue += result.Revenue;
            row.Manual[result.Key.Kind] = row.Manual.GetValueOrDefault(result.Key.Kind) + result.Count;
        }

        // Keep the two attribution models separate. Never add first-touch and last-touch results,
        // or manual estimates and verified activity, even when the campaign and period coincide.
        var links = await db.CampaignLinks
            .Where(l => l.WorkspaceId == workspace && ids.Contains(l.ProductId))
            .Select(l => new { l.Id, l.ActionId, l.CampaignId }).ToDictionaryAsync(l => l.Id, ct);
        var verified = await db.ProductEvents
            .Where(e => e.WorkspaceId == workspace && ids.Contains(e.ProductId) && e.OccurredAt >= start && e.OccurredAt < end)
            .GroupBy(e => new { e.ProductId, e.Attribution, e.FirstLinkId, e.LastLinkId, e.Kind })
            .Select(g => new { g.Key, Count = g.LongCount(), Amount = g.Sum(e => e.AmountCents) }).ToListAsync(ct);
        foreach (var result in verified)
        {
            var key = result.Key;
            var last = links.GetValueOrDefault(key.LastLinkId ?? Guid.Empty);
            var first = links.GetValueOrDefault(key.FirstLinkId ?? Guid.Empty);
            if (key.Kind == "activation" && first != null)
            {
                var initial = For(key.ProductId, first.CampaignId, first.ActionId, "campaign");
                if (initial != null) initial.First += result.Count;
            }
            var row = For(key.ProductId, last?.CampaignId, last?.ActionId, last != null ? "campaign" : key.Attribution);
            if (row == null) continue;
            switch (key.Kind)
            {
                case "visit": row.Visits += result.Count; break;
                case "signup": row.Signups += result.Count; break;
                case "activation":
                    row.Activations += result.Count;
                    if (key.Attribution == "unknown") row.Unknown += result.Count;
                    break;
                case "sale": row.Revenue += result.Amount; break;
                case "refund": row.Revenue -= result.Amount; break;
            }
        }
        if (metrics.Count > 1000) throw new RuleException(413, "Narrow the report to a campaign or a smaller time window.");
        return new Analytics(start, end, products.Any(p => p.IsSample),
            metrics.OrderByDescending(m => m.Value.Activations).ThenBy(m => m.Key.Channel).ThenBy(m => m.Key.ActionId)
                .Select(m => new AnalyticsRow(m.Key.ProductId, m.Key.CampaignId, m.Key.ActionId, m.Key.Channel,
                    m.Value.Minutes, m.Value.Spend, m.Value.Visits, m.Value.Activations, m.Value.Signups,
                    m.Value.Revenue, m.Value.Manual.Select(kv => new ManualTotal(kv.Key, kv.Value)).ToArray(),
                    m.Value.ManualRevenue, m.Value.First, m.Value.Unknown)).ToArray());
    }
}
