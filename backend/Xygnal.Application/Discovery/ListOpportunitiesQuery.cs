using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

public sealed record ListOpportunitiesQuery(Actor Actor, Guid? ProductId = null, string? Q = null, string? Status = null,
    string? Kind = null, string? Cursor = null, int? Limit = null) : IRequest<ListPage<OpportunityView>>;

public sealed class ListOpportunitiesQueryValidator : AbstractValidator<ListOpportunitiesQuery>
{
    public ListOpportunitiesQueryValidator()
    {
        RuleFor(x => x.Q).SearchText();
        RuleFor(x => x.Status).OpportunityStatus();
        RuleFor(x => x.Kind).OpportunityKind();
    }
}

public sealed class ListOpportunitiesQueryHandler(IXygnalDbContext db, OpportunityAccess access)
    : IRequestHandler<ListOpportunitiesQuery, ListPage<OpportunityView>>
{
    private static readonly ListOrder<Opportunity> Best = ListOrder<Opportunity>.ByDescending(o => o.Score)
        .ThenByDescending(o => o.UpdatedAt).ThenBy(o => o.Id);
    private static readonly ListOrder<Opportunity> Soonest = ListOrder<Opportunity>.By(o => o.Deadline ?? DateOnly.MaxValue)
        .ThenByDescending(o => o.Score).ThenByDescending(o => o.UpdatedAt).ThenBy(o => o.Id);

    public async Task<ListPage<OpportunityView>> Handle(ListOpportunitiesQuery request, CancellationToken ct)
    {
        var actor = request.Actor;
        Rules.Require(actor.Allows("read"));
        var rows = access.Filter(actor, request.ProductId, request.Status, request.Kind).AsNoTracking();
        if (Rules.Clean(request.Q) is { } words) rows = db.Matching(rows, words);
        var page = await (request.Status == "due" ? Soonest : Best).PageAsync(rows, request.Cursor, request.Limit, ct);
        return new(await access.ViewAsync(actor, page.Items, ct), page.NextCursor);
    }
}
