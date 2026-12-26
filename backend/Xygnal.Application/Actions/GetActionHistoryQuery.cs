namespace Xygnal.Application.Actions;

public sealed record GetActionHistoryQuery(Actor Actor, Guid Id) : IRequest<IReadOnlyList<ActionChangeView>>;

public sealed class GetActionHistoryQueryHandler(IXygnalDbContext db, TimeProvider clock)
    : IRequestHandler<GetActionHistoryQuery, IReadOnlyList<ActionChangeView>>
{
    public async Task<IReadOnlyList<ActionChangeView>> Handle(GetActionHistoryQuery request, CancellationToken ct)
    {
        var (actor, id) = request;
        Rules.Require(!actor.IsDelegated, "Sign in to view revision history.");
        await ActionAccess.GetAsync(db, actor, id, clock.GetUtcNow(), ct);
        return await db.WorkChanges.Where(h => h.WorkspaceId == actor.WorkspaceId && h.WorkItemId == id)
            .OrderByDescending(h => h.Revision).Take(50)
            .Select(h => new ActionChangeView(h.Revision, h.At, h.Title, h.Body, h.Status, h.Destination, h.ImageDigest)).ToListAsync(ct);
    }
}
