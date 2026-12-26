namespace Xygnal.Application.Discovery;

public sealed record GetOpportunityQuery(Actor Actor, Guid Id) : IRequest<OpportunityView>;

public sealed class GetOpportunityQueryHandler(IXygnalDbContext db, OpportunityAccess access)
    : IRequestHandler<GetOpportunityQuery, OpportunityView>
{
    public async Task<OpportunityView> Handle(GetOpportunityQuery request, CancellationToken ct)
    {
        var (actor, id) = request;
        Rules.Require(actor.Allows("read"));
        var item = await access.FindAsync(actor, id, ct);
        var signals = await access.Evidence(actor, access.Visible(actor).Where(o => o.Id == id))
            .OrderByDescending(s => s.ObservedAt).Take(100).ToListAsync(ct);
        // Who decided what stays in the workspace.
        var history = actor.IsDelegated ? null : await db.Reviews.Where(r => r.WorkspaceId == actor.WorkspaceId
            && r.OpportunityId == id).OrderByDescending(r => r.At).Take(100)
            .Select(r => new DecisionView(r.At, r.By, r.Decision, r.Reason)).ToListAsync(ct);
        return await access.ViewAsync(actor, item, ct) with { Signals = signals, History = history };
    }
}
