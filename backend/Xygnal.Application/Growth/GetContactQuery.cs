using Xygnal.Application.Actions;
using Xygnal.Application.Discovery;

namespace Xygnal.Application.Growth;

public sealed record GetContactQuery(Actor Actor, Guid Id) : IRequest<ContactDetail>;

public sealed class GetContactQueryHandler(IXygnalDbContext db, OpportunityAccess matches, TimeProvider clock)
    : IRequestHandler<GetContactQuery, ContactDetail>
{
    public async Task<ContactDetail> Handle(GetContactQuery request, CancellationToken ct)
    {
        var actor = request.Actor;
        GrowthRules.RequireAdmin(actor);
        var contact = await db.Contacts.GetAsync(actor, request.Id, ct);
        var history = await db.JourneyEntries.AsNoTracking().Where(j => j.WorkspaceId == contact.WorkspaceId &&
                j.ProductId == contact.ProductId && j.ContactId == contact.Id)
            .OrderByDescending(j => j.At).Select(j => new ContactEntryView(j.At, j.Kind, j.Detail)).ToListAsync(ct);
        var match = await matches.Visible(actor).Where(o => o.Id == contact.OpportunityId).Select(o => o.Title).SingleOrDefaultAsync(ct);
        var actions = await ActionAccess.Visible(db, actor, clock.GetUtcNow())
            .Where(w => w.ContactId == contact.Id || (contact.OpportunityId != null && w.OpportunityId == contact.OpportunityId))
            .OrderByDescending(w => w.UpdatedAt).Take(20)
            .Select(w => new ContactActionView(w.Id, w.Title, w.Status, w.DueAt)).ToListAsync(ct);
        return new(ContactView.Of(contact), history, match, actions);
    }
}
