namespace Xygnal.Application.Actions;

public sealed record GetActionQuery(Actor Actor, Guid Id) : IRequest<ActionView>;

public sealed class GetActionQueryHandler(IXygnalDbContext db, TimeProvider clock) : IRequestHandler<GetActionQuery, ActionView>
{
    public async Task<ActionView> Handle(GetActionQuery request, CancellationToken ct)
    {
        var (actor, id) = request;
        Rules.Require(actor.Allows("read"), "Read access required.");
        return ActionView.From(await ActionAccess.GetAsync(db, actor, id, clock.GetUtcNow(), ct));
    }
}
