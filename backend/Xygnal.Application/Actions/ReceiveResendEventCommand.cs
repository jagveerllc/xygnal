using System.Text.Json;
using Xygnal.Application.Growth;
using Xygnal.Domain.Actions;

namespace Xygnal.Application.Actions;

/// <summary>A delivery report from Resend. The signature covers the raw body, so it arrives unparsed.</summary>
public sealed record ReceiveResendEventCommand(Guid ConnectionId, string MessageId, string Timestamp, string Signature, byte[] Body)
    : IRequest;

public sealed class ReceiveResendEventCommandHandler(IXygnalDbContext db, ChannelService channels, TimeProvider clock)
    : IRequestHandler<ReceiveResendEventCommand>
{
    public async Task Handle(ReceiveResendEventCommand request, CancellationToken ct)
    {
        var (connectionId, messageId, timestamp, signature, body) = request;
        var g = await db.ChannelGrants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == connectionId && g.Channel == Channel.Resend, ct);
        var now = clock.GetUtcNow();
        if (g == null || channels.WebhookSecret(g) is not { } secret || !ResendSignature.IsValid(secret, now, messageId, timestamp, signature, body))
            throw new RuleException(401, "Invalid callback.");
        await using var transaction = await db.BeginWorkspaceWriteAsync(g.WorkspaceId, ct);
        if (await db.DeliveryEvents.AnyAsync(e => e.WorkspaceId == g.WorkspaceId && e.ConnectionId == connectionId &&
            e.MessageId == messageId, ct)) return;
        JsonElement json;
        try { json = JsonSerializer.Deserialize<JsonElement>(body); }
        catch (JsonException) { throw new RuleException(400, "Invalid event."); }
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("email_id", out var emailId) ||
            emailId.ValueKind != JsonValueKind.String || !Guid.TryParse(emailId.GetString(), out var receipt)
            || !json.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String) throw new RuleException(400, "Missing receipt.");
        var state = type.GetString() switch
        {
            "email.bounced" or "email.complained" or "email.suppressed" => "bounced",
            "email.delivered" => "delivered",
            "email.failed" => "failed",
            "email.sent" => "accepted",
            _ => null
        };
        if (state == null) return;
        var rows = db.WorkItems.Where(w => w.WorkspaceId == g.WorkspaceId && w.ProductId == g.ProductId &&
            w.ConnectionId == g.Id && w.Channel == Channel.Resend);
        var w = await rows.SingleOrDefaultAsync(w => w.Receipt == receipt.ToString(), ct);
        if (w == null && data.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object &&
            tags.TryGetProperty("xygnal_delivery", out var tag) && tag.ValueKind == JsonValueKind.String && Guid.TryParse(tag.GetString(), out var delivery))
            // A manual check does not invalidate provider evidence. A delayed complaint can
            // be the first callback after a timeout, even after an operator reconciled it.
            w = await rows.SingleOrDefaultAsync(w => w.Receipt == null &&
                (w.Status == "uncertain" || w.Status == "dispatching" || w.Status == "checked")
                && db.Deliveries.Any(d => d.WorkspaceId == g.WorkspaceId && d.Id == delivery && d.WorkItemId == w.Id), ct);
        if (w == null) return;
        db.DeliveryEvents.Add(new DeliveryEvent { WorkspaceId = g.WorkspaceId, ConnectionId = g.Id, MessageId = messageId, At = now });
        // A late 'sent' event cannot reverse a delivery or erase a suppression.
        if (w.Status != state && w.Status != "bounced" && (state == "bounced" || w.Status is "accepted" or "uncertain" or "dispatching" or "checked"))
        {
            w.Receipt = receipt.ToString();
            db.WorkChanges.Add(w.Change(null, now, state));
            if (state == "bounced")
            {
                // A delayed complaint refers to the address at send time. Never suppress a corrected address.
                if (!data.TryGetProperty("to", out var to) || to.ValueKind != JsonValueKind.Array ||
                    to.GetArrayLength() != 1 || to[0].ValueKind != JsonValueKind.String || !GrowthRules.IsAddress(to[0].GetString()))
                    throw new RuleException(400, "Missing delivery address.");
                await ContactConsent.SuppressAddressAsync(db, g.WorkspaceId, g.ProductId, to[0].GetString()!, now, ct);
            }
        }
        await db.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
    }
}
