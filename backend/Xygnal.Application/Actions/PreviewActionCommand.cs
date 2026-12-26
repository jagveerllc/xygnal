namespace Xygnal.Application.Actions;

/// <summary>Exactly what approving would send, and the token that approves nothing but this.</summary>
public sealed record PreviewActionCommand(Actor Actor, Guid Id, int Revision) : IRequest<ActionPreview>;

public sealed class PreviewActionCommandHandler(IXygnalDbContext db, TimeProvider clock, ApprovalService approvals)
    : IRequestHandler<PreviewActionCommand, ActionPreview>
{
    public async Task<ActionPreview> Handle(PreviewActionCommand request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var action = await approvals.ReviewAsync(request.Actor, request.Id, request.Revision, now, ct);
        await DeliveryRules.EvidenceAsync(db, action, now, action.ConnectionId != null, ct);
        if (action.ConnectionId == null || action.Status != "review")
            throw new RuleException(409, "That step is not available for this action.");
        return await approvals.PreviewAsync(action, request.Actor, ct);
    }
}
