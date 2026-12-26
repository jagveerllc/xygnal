using Xygnal.Domain.Actions;

namespace Xygnal.Application.Actions;

/// <summary>Actions. What is open comes by its due date, the rest by its last change.</summary>
/// <param name="Status">One of <see cref="Statuses"/>, or null for all.</param>
/// <param name="Mine">Only those that the person owns.</param>
public sealed record ListActionsQuery(Actor Actor, Guid? ProductId = null, Guid? OpportunityId = null, Guid? CampaignId = null,
    string? Status = null, bool Mine = false, string? Cursor = null, int? Limit = null) : IRequest<ListPage<ActionView>>
{
    /// <summary><c>todo</c>: open, and theirs or nobody else's.</summary>
    public static readonly string[] Statuses = ["open", "todo", "closed"];
}

public sealed class ListActionsQueryValidator : AbstractValidator<ListActionsQuery>
{
    public ListActionsQueryValidator() =>
        RuleFor(x => x.Status).Must(status => status == null || ListActionsQuery.Statuses.Contains(status))
            .WithMessage("Unknown action status.");
}

public sealed class ListActionsQueryHandler(IXygnalDbContext db, TimeProvider clock)
    : IRequestHandler<ListActionsQuery, ListPage<ActionView>>
{
    private static readonly ListOrder<WorkItem> Newest = ListOrder<WorkItem>.ByDescending(w => w.UpdatedAt).ThenBy(w => w.Id);
    private static readonly ListOrder<WorkItem> Soonest = ListOrder<WorkItem>.By(w => w.DueAt ?? DateTimeOffset.MaxValue)
        .ThenByDescending(w => w.UpdatedAt).ThenBy(w => w.Id);

    public async Task<ListPage<ActionView>> Handle(ListActionsQuery request, CancellationToken ct)
    {
        var (actor, productId, opportunityId, campaignId, status, mine, cursor, limit) = request;
        Rules.Require(actor.Allows("read"), "Read access required.");
        var now = clock.GetUtcNow();
        var query = status switch
        {
            "todo" => ActionAccess.ToDo(db, actor, now),
            "open" => ActionAccess.Open(db, actor, now),
            "closed" => ActionAccess.Visible(db, actor, now)
                .Where(w => WorkItem.Done.Contains(w.Status) || WorkItem.Stopped.Contains(w.Status)),
            _ => ActionAccess.Visible(db, actor, now)
        };
        if (productId != null) query = query.Where(w => w.ProductId == productId);
        if (opportunityId != null) query = query.Where(w => w.OpportunityId == opportunityId);
        if (campaignId != null) query = query.Where(w => w.CampaignId == campaignId);
        if (mine) query = query.Where(w => w.OwnerId == actor.UserId);
        var order = status is "open" or "todo" ? Soonest : Newest;
        return (await order.PageAsync(query.AsNoTracking(), cursor, limit, ct)).Select(ActionView.From);
    }
}
