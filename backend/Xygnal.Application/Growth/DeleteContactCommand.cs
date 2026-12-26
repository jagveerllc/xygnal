namespace Xygnal.Application.Growth;

public sealed record DeleteContactCommand(Actor Actor, Guid Id, int Revision) : IRequest;

public sealed class DeleteContactCommandHandler(IXygnalDbContext db, TimeProvider clock) : IRequestHandler<DeleteContactCommand>
{
    public async Task Handle(DeleteContactCommand request, CancellationToken ct)
    {
        GrowthRules.RequireAdmin(request.Actor);
        await using var tx = await db.BeginWorkspaceWriteAsync(request.Actor.WorkspaceId, ct);
        var contact = await db.Contacts.GetAsync(request.Actor, request.Id, ct);
        Rules.Revision(contact.Revision, request.Revision);
        await ContactConsent.EraseAsync(db, contact, clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
    }
}
