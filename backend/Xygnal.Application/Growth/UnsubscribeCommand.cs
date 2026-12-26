using Microsoft.AspNetCore.DataProtection;
using Xygnal.Domain.Growth;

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
        var contact = await db.Contacts.SingleOrDefaultAsync(c => c.WorkspaceId == target.WorkspaceId &&
            c.ProductId == target.ProductId && c.AddressKey == target.AddressKey, ct);
        if (contact != null)
            await ContactConsent.SuppressAsync(db, contact, null, "Recipient unsubscribed.", false, clock.GetUtcNow(), ct);
        else if (await db.Products.AnyAsync(p => p.WorkspaceId == target.WorkspaceId && p.Id == target.ProductId, ct)
            && !await db.EmailSuppressions.AnyAsync(s => s.WorkspaceId == target.WorkspaceId &&
                s.ProductId == target.ProductId && s.AddressKey == target.AddressKey, ct))
            db.EmailSuppressions.Add(new EmailSuppression
            {
                WorkspaceId = target.WorkspaceId, ProductId = target.ProductId, AddressKey = target.AddressKey
            });

        await db.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
    }
}
