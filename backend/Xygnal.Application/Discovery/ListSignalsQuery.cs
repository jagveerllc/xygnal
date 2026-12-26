namespace Xygnal.Application.Discovery;

public sealed record ListSignalsQuery(Actor Actor, Guid? ProductId = null, string? Q = null, string? Status = null,
    string? Kind = null, string? Cursor = null, int? Limit = null) : IRequest<ListPage<SignalView>>;

/// <summary>A signal's earlier versions, newest first.</summary>
public sealed record ListSignalRevisionsQuery(Actor Actor, Guid SignalId) : IRequest<IReadOnlyList<SignalRevisionView>>;

public sealed class ListSignalsQueryValidator : AbstractValidator<ListSignalsQuery>
{
    public ListSignalsQueryValidator()
    {
        RuleFor(x => x.Q).SearchText();
        RuleFor(x => x.Status).OpportunityStatus();
        RuleFor(x => x.Kind).OpportunityKind();
    }
}

public sealed class ListSignalsQueryHandler(IXygnalDbContext db, OpportunityAccess access)
    : IRequestHandler<ListSignalsQuery, ListPage<SignalView>>
{
    private static readonly ListOrder<SignalView> Newest = ListOrder<SignalView>.ByDescending(s => s.ObservedAt).ThenBy(s => s.Id);

    public async Task<ListPage<SignalView>> Handle(ListSignalsQuery request, CancellationToken ct)
    {
        var actor = request.Actor;
        Rules.Require(actor.Allows("read"));
        var rows = access.Evidence(actor, access.Filter(actor, request.ProductId, request.Status, request.Kind));
        if (Rules.Clean(request.Q) is { } words) rows = db.Matching(rows, words);
        return await Newest.PageAsync(rows, request.Cursor, request.Limit, ct);
    }
}

public sealed class ListSignalRevisionsQueryHandler(IXygnalDbContext db, OpportunityAccess access)
    : IRequestHandler<ListSignalRevisionsQuery, IReadOnlyList<SignalRevisionView>>
{
    public async Task<IReadOnlyList<SignalRevisionView>> Handle(ListSignalRevisionsQuery request, CancellationToken ct)
    {
        var (actor, id) = request;
        Rules.Require(!actor.IsDelegated);
        if (!await access.Evidence(actor, access.Visible(actor)).AnyAsync(s => s.Id == id, ct))
            throw new RuleException(404, "Signal not found.");
        return await db.SignalRevisions.Where(s => s.WorkspaceId == actor.WorkspaceId && s.SignalId == id)
            .OrderByDescending(s => s.Revision).Take(50)
            .Select(s => new SignalRevisionView(s.WorkspaceId, s.SignalId, s.Revision, s.Title, s.Text, s.Url, s.Deadline, s.ObservedAt))
            .ToListAsync(ct);
    }
}
