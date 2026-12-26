namespace Xygnal.Application.Growth;

public sealed record DisableCampaignLinkCommand(Actor Actor, Guid Id) : IRequest;

public sealed class DisableCampaignLinkCommandHandler(IXygnalDbContext db, TimeProvider clock)
    : IRequestHandler<DisableCampaignLinkCommand>
{
    public async Task Handle(DisableCampaignLinkCommand request, CancellationToken ct)
    {
        var (actor, id) = request;
        GrowthRules.RequireMember(actor);
        await using var transaction = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var link = await db.CampaignLinks.SingleOrDefaultAsync(l => l.WorkspaceId == actor.WorkspaceId && l.Id == id, ct)
            ?? throw new RuleException(404, "Link not found.");
        link.DisabledAt ??= clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
    }
}
