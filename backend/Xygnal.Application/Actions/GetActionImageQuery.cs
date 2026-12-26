namespace Xygnal.Application.Actions;

/// <summary>The JPEG that the action would publish.</summary>
public sealed record GetActionImageQuery(Actor Actor, Guid Id) : IRequest<byte[]>;

public sealed class GetActionImageQueryHandler(IXygnalDbContext db, TimeProvider clock) : IRequestHandler<GetActionImageQuery, byte[]>
{
    public async Task<byte[]> Handle(GetActionImageQuery request, CancellationToken ct)
    {
        Rules.Require(!request.Actor.IsDelegated, "Sign in to view media.");
        var action = await ActionAccess.GetAsync(db, request.Actor, request.Id, clock.GetUtcNow(), ct);
        return await DeliveryRules.ImageAsync(db, action, ct);
    }
}
