namespace Xygnal.Application.Growth;

/// <summary>A result that didn't happen no longer counts. It stays in the history.</summary>
public sealed record RemoveOutcomeCommand(Actor Actor, Guid Id) : IRequest;

public sealed class RemoveOutcomeCommandHandler(IXygnalDbContext db, TimeProvider clock) : IRequestHandler<RemoveOutcomeCommand>
{
    public async Task Handle(RemoveOutcomeCommand request, CancellationToken ct)
    {
        var (actor, id) = request;
        Rules.Require(actor.IsMember && !actor.IsDelegated, "Sign in as a member to remove a result.");
        var now = clock.GetUtcNow();
        (await OutcomeAccess.GetAsync(db, actor, id, now, ct)).ReplacedAt = now;
        await db.SaveChangesAsync(ct);
    }
}
