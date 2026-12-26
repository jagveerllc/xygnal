using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>Creates a product's event key, or replaces its secret. The secret is shown only in this answer.</summary>
public sealed record IssueEventKeyCommand(Actor Actor, KeyRequest Input) : IRequest<IssuedKey>;

public sealed class IssueEventKeyCommandHandler(IXygnalDbContext db, IDataProtectionProvider protection, TimeProvider clock)
    : IRequestHandler<IssueEventKeyCommand, IssuedKey>
{
    public async Task<IssuedKey> Handle(IssueEventKeyCommand request, CancellationToken ct)
    {
        var (actor, input) = request;
        GrowthRules.RequireAdmin(actor);
        if (!await db.Products.AnyAsync(p => p.WorkspaceId == actor.WorkspaceId && p.Id == input.ProductId && !p.IsSample, ct))
            throw new RuleException(400, "Use a real product to record verified events.");
        var key = await db.EventKeys.SingleOrDefaultAsync(k =>
            k.WorkspaceId == actor.WorkspaceId && k.ProductId == input.ProductId, ct);
        Rules.Revision(key?.Revision ?? 0, input.Revision);
        if (key == null)
        {
            key = new EventKey { WorkspaceId = actor.WorkspaceId, ProductId = input.ProductId, Revision = 0 };
            db.EventKeys.Add(key);
        }
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        key.IssuedAt = clock.GetUtcNow();
        key.OwnerId = actor.UserId;
        key.ProtectedSecret = EventSecret.Protect(protection, key, secret);
        key.Revision++;
        await db.SaveChangesAsync(ct);
        return new IssuedKey(key.Id, secret, key.Revision);
    }
}
