using Jagveer.Platform.Runtime.OutsideAccounts;
using Xygnal.Application.Actions;

namespace Xygnal.Application.Products;

/// <summary>Deletes a product with everything it owns: sources, opportunities, actions, campaigns and contacts.</summary>
public sealed record DeleteProductCommand(Actor Actor, Guid Id, int Revision) : IRequest;

public sealed class DeleteProductCommandHandler(IXygnalDbContext db, IOutsideAccounts accounts, TimeProvider clock)
    : IRequestHandler<DeleteProductCommand>
{
    public async Task Handle(DeleteProductCommand request, CancellationToken ct)
    {
        var actor = request.Actor;
        ProductAccess.RequireAdmin(actor);
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var product = await db.Products.GetAsync(actor.WorkspaceId, request.Id, ct);
        if (product.IsSample) throw new RuleException(409, "Remove the sample products together under Settings.");
        Rules.Revision(product.Revision, request.Revision);

        // Cancel the queued messages first, so the dispatcher can't start one while the product goes. One that it has
        // already started may reach the provider, and its result needs somewhere to go.
        var actions = db.WorkItems.Where(w => w.WorkspaceId == actor.WorkspaceId && w.ProductId == product.Id);
        var waiting = await actions.Where(w => w.Status == "queued").ToListAsync(ct);
        await DeliveryRules.ReturnPlacesAsync(db, actor.WorkspaceId, [.. waiting.Select(w => w.Id)], ct);
        foreach (var queued in waiting)
            db.WorkChanges.Add(queued.Change(actor.UserId, clock.GetUtcNow(), "canceled", "The product was deleted."));
        await db.SaveChangesAsync(ct);
        if (await actions.AnyAsync(w => w.Status == "dispatching", ct))
            throw new RuleException(409, "A message for this product is being sent. Try again in a few minutes.");

        await accounts.RemoveAsync(db.OutsideAccounts.Where(a => db.ChannelGrants.Any(g => g.Id == a.OwnerId && g.ProductId == product.Id)), ct);
        // The database cascades. Nothing under the product may stay tracked, or EF would order deletes of its own.
        db.ChangeTracker.Clear();
        db.Products.Remove(product);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
    }
}
