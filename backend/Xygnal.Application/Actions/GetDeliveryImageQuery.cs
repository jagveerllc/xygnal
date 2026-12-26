using Microsoft.AspNetCore.DataProtection;

namespace Xygnal.Application.Actions;

/// <summary>The image behind a temporary address, only while its action is being sent.</summary>
public sealed record GetDeliveryImageQuery(string Token) : IRequest<byte[]>;

public sealed class GetDeliveryImageQueryHandler(IXygnalDbContext db, IDataProtectionProvider protection, TimeProvider clock)
    : IRequestHandler<GetDeliveryImageQuery, byte[]>
{
    public async Task<byte[]> Handle(GetDeliveryImageQuery request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var action = DeliveryImageToken.Read(protection, request.Token) is not { } token ? null
            : await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.WorkspaceId == token.WorkspaceId &&
                w.Id == token.ActionId && w.Channel == Channel.Instagram && w.Status == "dispatching" &&
                db.Deliveries.Any(d => d.WorkspaceId == token.WorkspaceId && d.WorkItemId == w.Id && d.Id == token.DeliveryId &&
                    d.StartedAt > now.AddMinutes(-2) && d.ExpiresAt > now), ct);
        return await DeliveryRules.ImageAsync(db, action ?? throw new RuleException(404, "Media unavailable."), ct);
    }
}
