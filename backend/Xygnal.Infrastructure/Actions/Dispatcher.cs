using Jagveer.Platform.Runtime.Accounts;
using Microsoft.AspNetCore.DataProtection;
using Xygnal.Application.Actions;
using Xygnal.Application.Workspaces;
using Xygnal.Domain.Actions;

namespace Xygnal.Infrastructure.Actions;

/// <summary>Sends one approved action at a time, at most once.</summary>
public sealed class Dispatcher(XygnalDbContext db, TimeProvider time, IAuthority authority, ApprovalService approvals,
    ChannelService channels, IProviderApi provider, IDataProtectionProvider protection, AppInstance app) : IPass
{
    /// <summary>How far to look for one that can be sent now.</summary>
    private const int Queue = 200;

    // Another worker may claim a queued item between listing and loading it.
    // Only a dispatch that has actually gone stale can be marked uncertain.
    private IQueryable<WorkItem> Ready(DateTimeOffset stale) =>
        db.WorkItems.Where(w => w.Status == "queued" || (w.Status == "dispatching" && w.UpdatedAt < stale));

    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var stale = time.GetUtcNow().AddMinutes(-5);
        var turns = await Ready(stale)
            .Join(db.Deliveries, w => new { w.WorkspaceId, w.Id }, d => new { d.WorkspaceId, Id = d.WorkItemId },
                (w, d) => new { w.Id, w.UpdatedAt, d.ApproverId })
            .OrderBy(t => t.UpdatedAt).ThenBy(t => t.Id).Take(Queue).ToListAsync(ct);
        // One person's message that has to wait for Accounts doesn't hold up the others.
        foreach (var turn in turns.DistinctBy(t => t.ApproverId))
        {
            if (await SendAsync(turn.Id, stale, ct)) return true;
            db.ChangeTracker.Clear();
        }
        return false;
    }

    /// <returns>False when it isn't its turn: another worker has it, or it waits.</returns>
    private async Task<bool> SendAsync(Guid id, DateTimeOffset stale, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (await Ready(stale).SingleOrDefaultAsync(w => w.Id == id, ct) is not { } w) return false;
        var d = await db.Deliveries.SingleAsync(d => d.WorkspaceId == w.WorkspaceId && d.WorkItemId == w.Id, ct);
        if (w.Status == "dispatching" || d.StartedAt != null)
        {
            db.WorkChanges.Add(w.Change(null, now, DeliveryReceipt.Uncertain.Status, DeliveryReceipt.Uncertain.Problem));
            await db.SaveChangesAsync(ct);
            return true;
        }
        if (!Ended(d, now) && !await CanAskAsync(w, d, ct)) return false;

        // The WorkItem revision and history key arbitrate concurrent workers, cancellation, and revocation.
        // Commit before the network call. A timeout or crash can never cause a second provider submission.
        db.WorkChanges.Add(w.Change(null, now, "dispatching"));
        d.StartedAt = now;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return false; }

        DeliveryReceipt receipt;
        var transmitting = false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var bounded = timeout.Token;
        try
        {
            var ready = await Validate(w, d, bounded);
            var providerWorkspace = await channels.VerifyAsync(ready, bounded);
            string? container = null;
            if (w.Channel == Channel.Instagram)
            {
                CheckDeadline(d, ready);
                var url = new DeliveryImageToken(w.WorkspaceId, w.Id, d.Id).Url(protection, app);
                container = await provider.StageImageAsync(ready.Grant, await channels.TokenAsync(ready.Grant, bounded), w, url, bounded);
            }
            // Account checks and upload may take time. Re-read authority, evidence, opt-out and grant just before the write.
            ready = await Validate(w, d, bounded);
            var token = await channels.TokenAsync(ready.Grant, bounded);
            // Authority lookups can cross an approval, evidence or month boundary.
            CheckDeadline(d, ready);
            transmitting = true;
            receipt = await provider.PublishAsync(ready, token, d.Id, container, providerWorkspace, bounded);
        }
        catch (AccountsUnavailableException) when (!transmitting)
        {
            db.WorkChanges.Add(w.Change(null, time.GetUtcNow(), "queued"));
            d.StartedAt = null;
            await db.SaveChangesAsync(ct);
            return false;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            receipt = transmitting ? DeliveryReceipt.Uncertain :
                new DeliveryReceipt("canceled", Problem: ex is ProblemException ? ex.Message : "The account or permissions could not be verified.");
        }
        await using var tx = transmitting ? null : await db.BeginWorkspaceWriteAsync(w.WorkspaceId, ct);
        if (!transmitting) await DeliveryRules.ReturnPlacesAsync(db, w.WorkspaceId, [w.Id], ct);
        w.Receipt = receipt.Id;
        db.WorkChanges.Add(w.Change(null, time.GetUtcNow(), receipt.Status, receipt.Problem));
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>Whether Accounts can say now what the people behind a message may do.</summary>
    private async Task<bool> CanAskAsync(WorkItem w, Delivery d, CancellationToken ct)
    {
        var owner = await db.ChannelGrants.Where(g => g.WorkspaceId == w.WorkspaceId && g.Id == w.ConnectionId)
            .Select(g => (Guid?)g.CreatedBy).SingleOrDefaultAsync(ct);
        try
        {
            await authority.ResolveAsync(w.WorkspaceId, d.ApproverId, ct);
            if (owner is { } person && person != d.ApproverId) await authority.ResolveAsync(w.WorkspaceId, person, ct);
            return true;
        }
        catch (AccountsUnavailableException) { return false; }
    }

    private static bool Ended(Delivery d, DateTimeOffset now) =>
        d.ExpiresAt <= now || DeliveryRules.Month(d.ApprovedAt) != DeliveryRules.Month(now);

    private void CheckDeadline(Delivery d, ResolvedAction? ready = null)
    {
        var now = time.GetUtcNow();
        if (Ended(d, now) || ready?.EvidenceExpiresAt <= now) throw new RuleException(409, "Approval expired.");
    }

    private async Task<ResolvedAction> Validate(WorkItem w, Delivery d, CancellationToken ct)
    {
        CheckDeadline(d);
        var actor = await authority.ResolveAsync(w.WorkspaceId, d.ApproverId, ct);
        DeliveryRules.RequireApprover(actor, w.WorkspaceId, d.Slot);
        if (actor!.UserId != d.ApproverId) throw new RuleException(403, "Approver changed.");
        var resolved = await approvals.ResolveAsync(w, actor, ct);
        if (resolved.Grant.CreatedBy != d.ApproverId)
        {
            var owner = await authority.ResolveAsync(w.WorkspaceId, resolved.Grant.CreatedBy, ct);
            DeliveryRules.RequireApprover(owner, w.WorkspaceId, d.Slot);
            if (owner!.UserId != resolved.Grant.CreatedBy) throw new RuleException(403, "Account owner changed.");
        }
        if (d.Fingerprint != resolved.Fingerprint || !await db.WorkItems.AsNoTracking().AnyAsync(item =>
            item.WorkspaceId == w.WorkspaceId && item.Id == w.Id && item.Status == "dispatching" && item.Revision == w.Revision, ct))
            throw new RuleException(409, "Approval no longer matches this delivery.");
        return resolved;
    }
}
