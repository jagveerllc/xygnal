using Xygnal.Application.Members;
using Xygnal.Domain.Actions;

namespace Xygnal.Application.Actions;

/// <summary>A step of a review: submit, ready, complete, reconcile, cancel or approve.</summary>
public sealed record DecideActionCommand(Actor Actor, Guid Id, string Step, ActionDecision Input) : IRequest<ActionView>;

public sealed class DecideActionCommandValidator : AbstractValidator<DecideActionCommand>
{
    public DecideActionCommandValidator() =>
        RuleFor(x => x.Input.Minutes).InclusiveBetween(0, 525_600).WithMessage("Use a number of minutes up to one year.");
}

public sealed class DecideActionCommandHandler(IXygnalDbContext db, TimeProvider clock, ApprovalService approvals, TeamNews news)
    : IRequestHandler<DecideActionCommand, ActionView>
{
    public async Task<ActionView> Handle(DecideActionCommand request, CancellationToken ct)
    {
        var (actor, id, step, input) = request;
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var now = clock.GetUtcNow();
        var action = await approvals.ReviewAsync(actor, id, input.Revision, now, ct);
        var connected = action.ConnectionId != null;
        // What somebody did by hand is done, whatever became of the match since.
        if (connected && step is not ("cancel" or "reconcile"))
            await DeliveryRules.EvidenceAsync(db, action, now, true, ct);

        string status;
        switch (step)
        {
            case "submit" when action.Status == "draft":
                status = "review";
                break;
            case "ready" when !connected && action.Status == "review":
                status = "ready";
                break;
            // Nobody else is there to review what a person does in their own workspace.
            case "complete" when !connected && (action.Status == "ready" || actor.IsPersonal && action.Status is "draft" or "review"):
            case "reconcile" when connected && action.Status == "uncertain":
                action.Evidence = Rules.Clean(Rules.Text(input.Evidence, connected ? 1 : 0, 1024, "What happened"));
                action.Minutes = input.Minutes;
                status = connected ? "checked" : "completed";
                break;
            case "cancel" when action.Status is "draft" or "review" or "ready" or "queued":
                if (action.Status == "queued") await DeliveryRules.ReturnPlacesAsync(db, actor.WorkspaceId, [action.Id], ct);
                status = "canceled";
                break;
            case "approve" when connected && action.Status == "review":
                await approvals.QueueAsync(action, actor, input.PreviewToken, ct);
                status = "queued";
                break;
            default:
                throw new RuleException(409, "That step is not available for this action.");
        }
        db.WorkChanges.Add(action.Change(actor.UserId, now, status));
        if (status == "review" && !actor.IsPersonal) await AskAsync(actor, action, ct);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return ActionView.From(action);
    }

    /// <summary>Tells the workspace's channel that somebody waits for a review.</summary>
    private async Task AskAsync(Actor actor, WorkItem action, CancellationToken ct)
    {
        var name = await db.Accounts.Where(a => a.Id == actor.UserId).Select(a => a.Name).SingleOrDefaultAsync(ct);
        var title = ActionAccess.TitleOutside(action.Title, action.ContactId, action.Channel,
            await ActionAccess.InternalMatches(db, actor.WorkspaceId).AnyAsync(id => id == action.OpportunityId, ct));
        await news.TellAsync(action.ProductId, TeamNews.Review, $"{name ?? "Somebody"} asks for a review: {title}", $"actions?actionId={action.Id}", null,
            new { ActionId = action.Id, action.ProductId }, ct);
    }
}
