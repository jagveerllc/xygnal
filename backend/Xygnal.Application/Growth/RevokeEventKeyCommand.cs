namespace Xygnal.Application.Growth;

public sealed record RevokeEventKeyCommand(Actor Actor, Guid Id, int Revision) : IRequest;

public sealed class RevokeEventKeyCommandHandler(IXygnalDbContext db) : IRequestHandler<RevokeEventKeyCommand>
{
    public async Task Handle(RevokeEventKeyCommand request, CancellationToken ct)
    {
        var (actor, id, revision) = request;
        GrowthRules.RequireAdmin(actor);
        var key = await db.EventKeys.SingleOrDefaultAsync(k => k.WorkspaceId == actor.WorkspaceId && k.Id == id, ct)
            ?? throw new RuleException(404, "Event key not found.");
        Rules.Revision(key.Revision, revision);
        db.EventKeys.Remove(key);
        await db.SaveChangesAsync(ct);
    }
}
