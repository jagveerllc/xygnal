using Xygnal.Application.Actions;
using Xygnal.Domain.Actions;

namespace Xygnal.Application.Growth;

/// <summary>What was done in a period and what came of it, action by action, to compare products and kinds of places.</summary>
public sealed record GetReportQuery(Actor Actor, Guid? ProductId, DateTimeOffset? From, DateTimeOffset? To) : IRequest<Report>;

public sealed class GetReportQueryHandler(IXygnalDbContext db, TimeProvider clock) : IRequestHandler<GetReportQuery, Report>
{
    private const int Most = 1000;

    public async Task<Report> Handle(GetReportQuery request, CancellationToken ct)
    {
        var (actor, productId, from, to) = request;
        Rules.Require(actor.Allows("read"), "Read permission is required.");
        var now = clock.GetUtcNow();
        var (start, end) = GrowthRules.Period(from, to, now);
        var workspace = actor.WorkspaceId;
        var products = await db.Products.Where(p => p.WorkspaceId == workspace && (productId == null ? !p.IsSample : p.Id == productId))
            .Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var ids = products.Keys.ToArray();

        var outcomes = db.ManualOutcomes.Where(o => o.WorkspaceId == workspace && ids.Contains(o.ProductId)
            && o.OccurredAt >= start && o.OccurredAt < end && o.ReplacedAt == null);
        var visible = ActionAccess.Visible(db, actor, now);
        var internalMatches = ActionAccess.InternalMatches(db, workspace);
        var actions = await db.WorkItems.Where(w => w.WorkspaceId == workspace && ids.Contains(w.ProductId))
            .Select(w => new { Item = w, Done = WorkItem.Done.Contains(w.Status) && w.DoneAt >= start && w.DoneAt < end })
            .Where(x => x.Done || outcomes.Any(o => o.ActionId == x.Item.Id))
            .OrderByDescending(x => x.Item.DoneAt ?? x.Item.UpdatedAt).ThenBy(x => x.Item.Id)
            .Select(x => new
            {
                x.Item.Id, x.Item.ProductId, x.Item.Title, x.Item.Destination, x.Item.DoneAt, x.Item.Minutes, x.Done,
                x.Item.OpportunityId, ForContact = x.Item.ContactId != null, Visible = visible.Any(v => v.Id == x.Item.Id),
                IsInternal = x.Item.OpportunityId != null && internalMatches.Contains(x.Item.OpportunityId.Value),
                Kind = db.Opportunities.Where(o => o.WorkspaceId == workspace && o.Id == x.Item.OpportunityId).Select(o => o.Kind).FirstOrDefault()
            })
            .Take(Most + 1).ToListAsync(ct);
        if (actions.Count > Most) throw new RuleException(413, "Choose one product or a shorter time.");

        var results = (await outcomes.GroupBy(o => new { o.ActionId, o.Kind })
                .Select(g => new
                {
                    g.Key.ActionId, g.Key.Kind, Count = g.Sum(o => (long)o.Count), Minutes = g.Sum(o => (long)o.Minutes),
                    Spend = g.Sum(o => o.SpendCents), Sales = g.Sum(o => o.RevenueCents)
                }).ToListAsync(ct))
            .ToLookup(o => o.ActionId);
        var verified = await db.ProductEvents
            .Where(e => e.WorkspaceId == workspace && ids.Contains(e.ProductId) && e.OccurredAt >= start && e.OccurredAt < end)
            .GroupBy(e => new { e.ProductId, e.Kind })
            .Select(g => new { g.Key.ProductId, g.Key.Kind, Count = g.LongCount(), Amount = g.Sum(e => e.AmountCents) }).ToListAsync(ct);

        return new(start, end,
            [.. actions.Select(a =>
            {
                var found = results[a.Id].ToArray();
                // A report is made to be passed on. Who was written to is nobody else's business, and what a source for
                // internal use only said stays inside Xygnal: an action often has the title and the address of its match.
                var title = a.ForContact ? "Message to a contact" : a.Visible ? ActionAccess.TitleOutside(a.Title, null, "", a.IsInternal)
                    : "An action that isn’t shown anymore";
                return new ReportRow(a.Visible ? a.Id : null, a.ProductId, products[a.ProductId],
                    a.OpportunityId == null ? null : a.Kind ?? "post", title, a.Visible && !a.IsInternal ? a.Destination : null,
                    a.Done ? a.DoneAt : null, (a.Done ? a.Minutes : 0) + found.Sum(o => o.Minutes), found.Sum(o => o.Spend),
                    found.Sum(o => o.Sales), [.. found.OrderBy(o => o.Kind).Select(o => new ManualTotal(o.Kind, o.Count))]);
            })],
            [.. verified.GroupBy(e => e.ProductId).Select(g =>
            {
                long Count(string kind) => g.Where(e => e.Kind == kind).Sum(e => e.Count);
                long Amount(string kind) => g.Where(e => e.Kind == kind).Sum(e => e.Amount);
                return new VerifiedTotal(g.Key, Count("visit"), Count("signup"), Count("activation"), Amount("sale") - Amount("refund"));
            })]);
    }
}
