using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Xygnal.Application.Growth;
using Xygnal.Domain.Actions;

namespace Xygnal.Application.Actions;

/// <summary>An action with everything its approval covers. <see cref="Fingerprint"/> changes when any of it does.</summary>
public sealed record ResolvedAction(WorkItem Work, ChannelGrant Grant, string Fingerprint, string FinalBody,
    string? Recipient, string? UnsubscribeUrl, string? ExternalId, DateTimeOffset? EvidenceExpiresAt);

/// <summary>Resolves what an approval covers, and queues a delivery for exactly that.</summary>
public sealed class ApprovalService(IXygnalDbContext db, AppInstance app, IDataProtectionProvider protection,
    TimeProvider clock, ChannelService channels)
{
    private sealed record Stamp(Guid Id, Guid ApproverId, int Revision, string Fingerprint, DateTimeOffset ExpiresAt);
    private readonly IDataProtector previews = protection.CreateProtector("xygnal.actions.preview.v1");

    /// <summary>The action at the revision that the person has seen.</summary>
    public async Task<WorkItem> ReviewAsync(Actor actor, Guid id, int revision, DateTimeOffset now, CancellationToken ct)
    {
        Rules.Require(actor.IsMember && !actor.IsDelegated, "Sign in as a member to review an action.");
        var action = await ActionAccess.GetAsync(db, actor, id, now, ct);
        Rules.Revision(action.Revision, revision);
        if (action.ConnectionId != null) ActionAccess.RequireAdmin(actor);
        return action;
    }

    public async Task<ResolvedAction> ResolveAsync(WorkItem w, Actor actor, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var grant = await DeliveryRules.GrantAsync(db, w, now, ct);
        channels.RequireActive(grant);
        // This can run inside a workspace write. Check local membership here and refresh
        // both people through Accounts before the dispatcher sends anything.
        if (grant.CreatedBy != actor.UserId && !await db.Memberships.AnyAsync(m => m.UserId == grant.CreatedBy &&
                m.WorkspaceId == w.WorkspaceId && (m.Role == "Owner" || m.Role == "Admin"), ct))
            throw new RuleException(403, "The person who connected this account must still administer this workspace.");
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(p =>
            p.WorkspaceId == w.WorkspaceId && p.Id == w.ProductId && !p.IsSample, ct);
        if (product == null) throw new RuleException(409, "Delivery requires a real, active product.");
        var evidence = await DeliveryRules.EvidenceAsync(db, w, now, true, ct);
        var sourceVersion = evidence?.Revision;
        string? recipient = null, unsubscribe = null;
        int? consentVersion = null;
        var finalBody = w.Body;
        if (w.Channel == Channel.Resend)
        {
            var contact = w.ContactId is Guid contactId
                ? await ContactConsent.GetAsync(db, w.WorkspaceId, w.ProductId, contactId, ct) : null;
            if (contact == null) throw new RuleException(409, "Marketing email consent is unavailable.");
            recipient = contact.Email;
            consentVersion = contact.Revision;
            unsubscribe = ContactConsent.UnsubscribeUrl(app, contact) ?? throw new RuleException(409, "Configure a public unsubscribe URL.");
            finalBody += $"\n\nUnsubscribe: {unsubscribe}";
        }
        if (w.Channel == Channel.Instagram) await DeliveryRules.ImageAsync(db, w, ct);
        // Exclude mutable worker state. Any material change invalidates the approved request.
        var fingerprint = Hashing.Sha256Json(new { w.WorkspaceId, w.ProductId, product.Revision, sourceVersion, w.OpportunityId,
            w.Id, w.CampaignId, w.Title, w.Channel, w.Destination, w.Subject, finalBody, w.Audience, w.ReplyToId, w.ImageDigest,
            w.AltText, w.DueAt, w.Cost, w.Currency, w.ConnectionId, grant.Endpoint, grant.Author, grant.ProviderId,
            grant.ExpiresAt, grant.IsTeam, w.ContactId, recipient, consentVersion, unsubscribe, actor.ExternalId });
        return new(w, grant, fingerprint, finalBody, recipient, unsubscribe, actor.ExternalId, evidence?.ExpiresAt);
    }

    private Task<MessageCounter?> CounterAsync(Actor actor, int month, CancellationToken ct) =>
        db.MessageCounters.SingleOrDefaultAsync(c => c.WorkspaceId == actor.WorkspaceId && c.Month == month, ct);

    public async Task<ActionPreview> PreviewAsync(WorkItem w, Actor actor, CancellationToken ct)
    {
        var counter = await CounterAsync(actor, DeliveryRules.Month(clock.GetUtcNow()), ct);
        DeliveryRules.RequireApprover(actor, w.WorkspaceId, (counter?.Count ?? 0) + 1);
        var resolved = await ResolveAsync(w, actor, ct);
        await channels.VerifyAsync(resolved, ct);
        var expires = clock.GetUtcNow().AddMinutes(10);
        var stamp = new Stamp(w.Id, actor.UserId, w.Revision, resolved.Fingerprint, expires);
        return new(ActionView.From(w), previews.Protect(JsonSerializer.Serialize(stamp)),
            expires, resolved.Recipient, resolved.FinalBody, resolved.UnsubscribeUrl, resolved.Grant.ProviderId, resolved.Grant.Endpoint);
    }

    /// <summary>Call it in a workspace write: it takes a place in the month's limit.</summary>
    public async Task QueueAsync(WorkItem w, Actor actor, string? token, CancellationToken ct)
    {
        Stamp? stamp = null;
        try
        {
            if (token is { Length: > 0 and < 2048 })
                stamp = JsonSerializer.Deserialize<Stamp>(previews.Unprotect(token));
        }
        catch (CryptographicException) { }
        var now = clock.GetUtcNow();
        if (stamp == null || stamp.ExpiresAt <= now || stamp.Id != w.Id || stamp.ApproverId != actor.UserId ||
            stamp.Revision != w.Revision) throw new RuleException(409, "Open a fresh preview before approving.");
        var month = DeliveryRules.Month(now);
        var counter = await CounterAsync(actor, month, ct);
        DeliveryRules.RequireApprover(actor, w.WorkspaceId, (counter?.Count ?? 0) + 1);
        var resolved = await ResolveAsync(w, actor, ct);
        if (resolved.Fingerprint != stamp.Fingerprint)
            throw new RuleException(409, "The account, evidence or recipient changed. Review again.");
        if (counter == null) db.MessageCounters.Add(counter = new MessageCounter { WorkspaceId = actor.WorkspaceId, Month = month });
        counter.Count++;
        db.Deliveries.Add(new Delivery
        {
            WorkspaceId = w.WorkspaceId, WorkItemId = w.Id, Fingerprint = resolved.Fingerprint, ApproverId = actor.UserId,
            ApprovedAt = now, ExpiresAt = now.AddMinutes(30), Slot = counter.Count
        });
    }
}
