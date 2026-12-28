using Microsoft.AspNetCore.DataProtection;

namespace Xygnal.Application.Growth;

/// <summary>An opt-out from an email's link. It never says whether the link was valid.</summary>
public sealed record UnsubscribeCommand(string Token) : IRequest;

public sealed class UnsubscribeCommandHandler(IXygnalDbContext db, IDataProtectionProvider protection, TimeProvider clock)
    : IRequestHandler<UnsubscribeCommand>
{
    public async Task Handle(UnsubscribeCommand request, CancellationToken ct)
    {
        var token = request.Token;
        if (token.Length is < 64 or > 1024) return;
        if (UnsubscribeToken.Read(protection, token) is not { } target) return;

        await using var transaction = await db.BeginWorkspaceWriteAsync(target.WorkspaceId, ct);
        var (now, reason) = (clock.GetUtcNow(), "Recipient unsubscribed.");
        var contact = await db.Contacts.SingleOrDefaultAsync(c => c.WorkspaceId == target.WorkspaceId &&
            c.ProductId == target.ProductId && c.AddressKey == target.AddressKey, ct);
        if (contact != null)
            await ContactConsent.SuppressAsync(db, contact, null, reason, false, now, ct);
        // The contact or its product may be gone by now.
        else if (await db.Workspaces.AnyAsync(w => w.Id == target.WorkspaceId, ct))
            await ContactConsent.SuppressGoneAsync(db, target.WorkspaceId, target.ProductId, target.AddressKey, reason, now, ct);

        await db.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
    }
}
