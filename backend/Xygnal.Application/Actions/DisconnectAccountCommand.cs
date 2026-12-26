using Jagveer.Platform.Runtime.OutsideAccounts;

namespace Xygnal.Application.Actions;

/// <summary>Deletes an account's credential and cancels what it hasn't sent.</summary>
public sealed record DisconnectAccountCommand(Actor Actor, Guid Id) : IRequest;

public sealed class DisconnectAccountCommandHandler(IXygnalDbContext db, IOutsideAccounts accounts, TimeProvider clock)
    : IRequestHandler<DisconnectAccountCommand>
{
    public async Task Handle(DisconnectAccountCommand request, CancellationToken ct)
    {
        var (actor, id) = request;
        ActionAccess.RequireAdmin(actor);
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var grant = await db.ChannelGrants.SingleOrDefaultAsync(g => g.WorkspaceId == actor.WorkspaceId && g.Id == id, ct)
            ?? throw new RuleException(404, "Account not found.");
        if (grant.RevokedAt != null) return;
        await accounts.RemoveAsync(db.OutsideAccounts.Where(a => a.OwnerId == id), ct);
        var now = clock.GetUtcNow();
        // The webhook secret stays: it only verifies callbacks, and bounces and complaints can still arrive.
        grant.RevokedAt = now;
        var pending = await db.WorkItems.Where(w => w.WorkspaceId == actor.WorkspaceId && w.ConnectionId == id &&
            (w.Status == "draft" || w.Status == "review" || w.Status == "queued" || w.Status == "dispatching")).ToListAsync(ct);
        await DeliveryRules.ReturnPlacesAsync(db, actor.WorkspaceId, [.. pending.Where(w => w.Status == "queued").Select(w => w.Id)], ct);
        foreach (var action in pending)
            db.WorkChanges.Add(action.Change(actor.UserId, now, action.Status == "dispatching" ? "uncertain" : "canceled",
                "Account disconnected."));
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
    }
}
