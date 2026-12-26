using Xygnal.Application.Growth;
using Xygnal.Application.Members;
using Xygnal.Domain.Actions;

namespace Xygnal.Application.Actions;

/// <summary>Creates a draft, or changes the one with <paramref name="Id"/>. Any change needs a new review.</summary>
public sealed record SaveActionCommand(Actor Actor, Guid? Id, ActionDraft Draft) : IRequest<ActionView>;

public sealed class SaveActionCommandValidator : AbstractValidator<SaveActionCommand>
{
    public SaveActionCommandValidator(ActionDraftValidator draft) => RuleFor(x => x.Draft).SetValidator(draft);
}

public sealed class SaveActionCommandHandler(IXygnalDbContext db, IImageProcessor images, Assignments assignments,
    TimeProvider clock)
    : IRequestHandler<SaveActionCommand, ActionView>
{
    public async Task<ActionView> Handle(SaveActionCommand request, CancellationToken ct)
    {
        var (actor, id, draft) = request;
        Rules.Require(actor.IsMember && actor.Allows("drafts"), "Draft access required.");
        if (draft.ConnectionId != null || draft.ContactId != null || draft.Channel == Channel.Resend)
            Rules.Require(actor.IsAdmin && !actor.IsDelegated,
                "Connected drafts require a signed-in administrator.");
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(p =>
                p.WorkspaceId == actor.WorkspaceId && p.Id == draft.ProductId, ct)
            ?? throw new RuleException(404, "Product not found.");
        var now = clock.GetUtcNow();
        var action = id is { } existing ? await EditableAsync(actor, existing, draft, now, ct) : new WorkItem
        {
            WorkspaceId = actor.WorkspaceId, ProductId = draft.ProductId, CreatedAt = now, CreatedBy = actor.UserId,
            OpportunityId = draft.OpportunityId, ConnectionId = draft.ConnectionId, ContactId = draft.ContactId
        };
        var given = draft.OwnerId != action.OwnerId;
        // Only admins see what goes to a contact.
        var forContact = draft.ContactId != null;
        if (given || forContact) await assignments.RequireMemberAsync(actor, draft.OwnerId, ct, admin: forContact);
        Apply(action, draft);
        if (action.CampaignId != null && !await db.Campaigns.AnyAsync(c => c.WorkspaceId == actor.WorkspaceId &&
                c.ProductId == action.ProductId && c.Id == action.CampaignId, ct))
            throw new RuleException(404, "Campaign not found.");
        // Somebody who began by hand can go on, also when the match was closed since.
        if (id == null || action.ConnectionId != null)
            await DeliveryRules.EvidenceAsync(db, action, now, actor.IsDelegated || action.ConnectionId != null, ct);
        if (action.ConnectionId != null)
        {
            if (product.IsSample) throw new RuleException(400, "Sample projects support manual actions only.");
            await ConnectAsync(action, draft, now, ct);
        }
        if (await db.WorkItems.AnyAsync(w => w.WorkspaceId == actor.WorkspaceId && w.ProductId == action.ProductId &&
                w.Id != action.Id && w.OpenKey == action.OpenKey, ct))
            throw new ProblemException("action-exists", 409, "Action exists",
                "This action already exists. Edit the open task or give this one a distinct title.");
        if (id == null) db.WorkItems.Add(action);
        db.WorkChanges.Add(action.Change(actor.UserId, now, "draft"));
        await db.SaveChangesAsync(ct);
        if (given)
        {
            var what = await ActionAccess.InternalMatches(db, actor.WorkspaceId).AnyAsync(id => id == action.OpportunityId, ct)
                ? $"an action for a match {TeamNews.Internal}" : forContact ? "an action for a contact" : $"the action “{action.Title}”";
            await assignments.TellAsync(actor, action.OwnerId, what, $"actions?actionId={action.Id}", $"action-{action.Id}-{action.Revision}", ct);
        }
        return ActionView.From(action);
    }

    private async Task<WorkItem> EditableAsync(Actor actor, Guid id, ActionDraft draft, DateTimeOffset now, CancellationToken ct)
    {
        var action = await ActionAccess.GetAsync(db, actor, id, now, ct);
        if (draft.Revision != action.Revision || action.Status is not ("draft" or "review" or "ready") ||
            actor.IsDelegated && action.Status != "draft")
            throw new RuleException(409, "This draft changed or is no longer editable. Refresh before editing.");
        if (draft.ProductId != action.ProductId || draft.ConnectionId != action.ConnectionId ||
            draft.ContactId != action.ContactId || draft.OpportunityId != action.OpportunityId)
            throw new RuleException(400, "To change product, evidence, recipient or account, start a new action.");
        return action;
    }

    private static void Apply(WorkItem action, ActionDraft draft)
    {
        action.Title = Rules.Clean(draft.Title)!;
        action.Body = Rules.Clean(draft.Body) ?? "";
        action.Subject = Rules.Clean(draft.Subject);
        action.Destination = Rules.Clean(draft.Destination);
        action.Channel = draft.Channel ?? Channel.Manual;
        action.Currency = (draft.Currency ?? "USD").ToUpperInvariant();
        action.Cost = draft.Cost;
        action.CampaignId = draft.CampaignId;
        action.OwnerId = draft.OwnerId;
        action.DueAt = draft.DueAt?.ToUniversalTime();
        action.ReplyToId = draft.ReplyToId;
        action.Audience = draft.Audience;
        action.AltText = Rules.Clean(draft.AltText);
        action.OpenKey = Hashing.Sha256Json(new
        {
            action.ConnectionId, action.Channel, action.Destination, action.ContactId, action.OpportunityId,
            action.ReplyToId, action.Audience, Title = action.Title.ToUpperInvariant()
        });
    }

    private async Task ConnectAsync(WorkItem action, ActionDraft draft, DateTimeOffset now, CancellationToken ct)
    {
        action.Author = (await DeliveryRules.GrantAsync(db, action, now, ct)).Author;
        if (action.ContactId is { } contact &&
            await ContactConsent.GetAsync(db, action.WorkspaceId, action.ProductId, contact, ct) == null)
            throw new RuleException(409, "Select an opted-in contact.");
        if (action.Channel != Channel.Instagram) return;
        if (draft.ImageBase64 != null)
        {
            var jpeg = images.CleanJpeg(draft.ImageBase64);
            var media = await db.ActionMedia.SingleOrDefaultAsync(m => m.WorkspaceId == action.WorkspaceId && m.WorkItemId == action.Id, ct);
            if (media == null)
                db.ActionMedia.Add(media = new ActionMedia { WorkspaceId = action.WorkspaceId, WorkItemId = action.Id });
            media.Jpeg = jpeg;
            action.ImageDigest = Hashing.Sha256(jpeg);
        }
        if (action.ImageDigest == null) throw new RuleException(400, "Include a JPEG.");
    }
}
