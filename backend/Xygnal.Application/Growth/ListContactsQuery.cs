using Xygnal.Application.Discovery;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>Contacts by their next follow-up, then by name.</summary>
/// <param name="Q">Part of a name, an address or a source.</param>
public sealed record ListContactsQuery(Actor Actor, Guid? ProductId = null, Guid? OpportunityId = null, string? Q = null,
    string? Cursor = null, int? Limit = null) : IRequest<ListPage<ContactView>>;

public sealed class ListContactsQueryValidator : AbstractValidator<ListContactsQuery>
{
    public ListContactsQueryValidator() => RuleFor(x => x.Q).SearchText();
}

public sealed class ListContactsQueryHandler(IXygnalDbContext db) : IRequestHandler<ListContactsQuery, ListPage<ContactView>>
{
    private static readonly ListOrder<Contact> Soonest = ListOrder<Contact>.By(c => c.FollowUpAt ?? DateTimeOffset.MaxValue)
        .ThenBy(c => c.Name).ThenBy(c => c.Id);

    public async Task<ListPage<ContactView>> Handle(ListContactsQuery request, CancellationToken ct)
    {
        GrowthRules.RequireAdmin(request.Actor);
        var rows = db.Contacts.AsNoTracking().Where(c => c.WorkspaceId == request.Actor.WorkspaceId &&
            (request.ProductId == null || c.ProductId == request.ProductId) &&
            (request.OpportunityId == null || c.OpportunityId == request.OpportunityId));
        if (Rules.Clean(request.Q)?.ToLowerInvariant() is { } text)
            rows = rows.Where(c => c.Name.ToLower().Contains(text) || c.Email.ToLower().Contains(text) || c.Source.ToLower().Contains(text));
        return (await Soonest.PageAsync(rows, request.Cursor, request.Limit, ct)).Select(ContactView.Of);
    }
}
