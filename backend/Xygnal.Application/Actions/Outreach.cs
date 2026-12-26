using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Actions;

/// <summary>Run in the caller's workspace write so revocation and draft invalidation commit together.</summary>
public static class Outreach
{
    /// <summary>Cancels what is still to be sent to a contact who withdrew consent.</summary>
    public static Task CancelAsync(IXygnalDbContext db, Contact contact, DateTimeOffset now, CancellationToken ct) =>
        RemoveAsync(db, contact.WorkspaceId, contact.ProductId, contact.Id, null, false, now, ct);

    /// <summary>Cancels a deleted contact's actions and removes their content.</summary>
    public static Task EraseAsync(IXygnalDbContext db, Contact contact, DateTimeOffset now, CancellationToken ct) =>
        RemoveAsync(db, contact.WorkspaceId, contact.ProductId, contact.Id, null, true, now, ct);

    /// <summary>Cancels the actions of an opportunity whose source is gone and removes their content.</summary>
    public static Task WithdrawAsync(IXygnalDbContext db, Opportunity opportunity, DateTimeOffset now, CancellationToken ct) =>
        RemoveAsync(db, opportunity.WorkspaceId, opportunity.ProductId, null, opportunity.Id, true, now, ct);

    private static async Task RemoveAsync(IXygnalDbContext db, Guid workspaceId, Guid productId, Guid? contactId,
        Guid? opportunityId, bool purge, DateTimeOffset now, CancellationToken ct)
    {
        var rows = db.WorkItems.Where(w => w.WorkspaceId == workspaceId && w.ProductId == productId);
        rows = contactId.HasValue ? rows.Where(w => w.ContactId == contactId) : rows.Where(w => w.OpportunityId == opportunityId);
        var matches = await rows.ToListAsync(ct);
        await DeliveryRules.ReturnPlacesAsync(db, workspaceId, [.. matches.Where(w => w.Status == "queued").Select(w => w.Id)], ct);
        foreach (var w in matches)
        {
            var pending = w.Status is "draft" or "review" or "ready" or "queued";
            // A dispatch already in flight may have reached the provider. Never claim it was canceled.
            if (w.Status == "dispatching") db.WorkChanges.Add(w.Change(null, now, "uncertain", "Verify delivery before taking any further action."));
            if (pending) db.WorkChanges.Add(w.Change(null, now, "canceled", "Source or consent withdrawn."));
            if (!purge) continue;
            if (contactId.HasValue) w.ContactId = null;
            w.Title = "Removed content";
            w.Body = "";
            w.Subject = w.Destination = w.AltText = w.ImageDigest = w.Evidence = null;
            w.OwnerId = null;
            w.Revision++;
            w.UpdatedAt = now;
        }
        if (!purge) return;
        var ids = matches.Select(w => w.Id).ToArray();
        db.WorkChanges.RemoveRange(await db.WorkChanges.Where(h => h.WorkspaceId == workspaceId && ids.Contains(h.WorkItemId)).ToListAsync(ct));
        // Remove newly staged history too. The just-canceled revision still has the old content.
        db.WorkChanges.RemoveRange(db.WorkChanges.Local.Where(h => h.WorkspaceId == workspaceId && ids.Contains(h.WorkItemId)).ToArray());
        db.ActionMedia.RemoveRange(await db.ActionMedia.Where(m => m.WorkspaceId == workspaceId && ids.Contains(m.WorkItemId)).ToListAsync(ct));
    }
}
