using Xygnal.Application.Actions;

namespace Xygnal.Application.Discovery;

/// <summary>What waits for somebody, by product. A product without anything is left out.</summary>
public sealed record ListWorkloadQuery(Actor Actor) : IRequest<IReadOnlyList<Workload>>;

/// <param name="New">Matches that nobody has decided about.</param>
/// <param name="Due">Deadlines within two weeks.</param>
/// <param name="Waiting">Qualified matches without an action.</param>
/// <param name="Open">Actions that aren't finished.</param>
public sealed record Workload(Guid ProductId, int New, int Due, int Waiting, int Open);

public sealed class ListWorkloadQueryHandler(IXygnalDbContext db, OpportunityAccess access, TimeProvider clock)
    : IRequestHandler<ListWorkloadQuery, IReadOnlyList<Workload>>
{
    public async Task<IReadOnlyList<Workload>> Handle(ListWorkloadQuery request, CancellationToken ct)
    {
        var actor = request.Actor;
        Rules.Require(actor.Allows("read"), "Read permission is required.");
        Task<Dictionary<Guid, int>> CountAsync(IQueryable<Guid> products) =>
            products.GroupBy(id => id).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

        var fresh = await CountAsync(access.Filter(actor, null, "new", null).Select(o => o.ProductId));
        var due = await CountAsync(access.Filter(actor, null, "due", null).Select(o => o.ProductId));
        var waiting = await CountAsync(access.Filter(actor, null, "waiting", null).Select(o => o.ProductId));
        var open = await CountAsync(ActionAccess.Open(db, actor, clock.GetUtcNow()).Select(w => w.ProductId));
        return [.. fresh.Keys.Union(due.Keys).Union(waiting.Keys).Union(open.Keys).Select(id => new Workload(id,
            fresh.GetValueOrDefault(id), due.GetValueOrDefault(id), waiting.GetValueOrDefault(id), open.GetValueOrDefault(id)))];
    }
}
