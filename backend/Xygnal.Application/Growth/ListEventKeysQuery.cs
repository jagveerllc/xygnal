namespace Xygnal.Application.Growth;

public sealed record ListEventKeysQuery(Actor Actor) : IRequest<IReadOnlyList<EventKeyView>>;

public sealed class ListEventKeysQueryHandler(IXygnalDbContext db) : IRequestHandler<ListEventKeysQuery, IReadOnlyList<EventKeyView>>
{
    public async Task<IReadOnlyList<EventKeyView>> Handle(ListEventKeysQuery request, CancellationToken ct)
    {
        GrowthRules.RequireAdmin(request.Actor);
        return await db.EventKeys.AsNoTracking().Where(k => k.WorkspaceId == request.Actor.WorkspaceId)
            .Select(k => new EventKeyView(k.Id, k.ProductId, k.IssuedAt, k.Revision)).ToListAsync(ct);
    }
}
