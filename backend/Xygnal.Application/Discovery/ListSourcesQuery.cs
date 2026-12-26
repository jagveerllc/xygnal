using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

public sealed record ListSourcesQuery(Actor Actor, string? Cursor = null, int? Limit = null) : IRequest<ListPage<SourceView>>;

public sealed class ListSourcesQueryHandler(IXygnalDbContext db, TimeProvider clock)
    : IRequestHandler<ListSourcesQuery, ListPage<SourceView>>
{
    private static readonly ListOrder<Source> ByName = ListOrder<Source>.By(s => s.Name).ThenBy(s => s.Id);

    public async Task<ListPage<SourceView>> Handle(ListSourcesQuery request, CancellationToken ct)
    {
        var (actor, cursor, limit) = request;
        Rules.Require(actor.Allows("read"));
        var rows = db.Sources.AsNoTracking().Where(s => s.WorkspaceId == actor.WorkspaceId && (!actor.IsDelegated || s.AllowExport));
        return (await ByName.PageAsync(rows, cursor, limit, ct)).Select(s => SourceRules.View(s, actor, clock.GetUtcNow()));
    }
}
