using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Xygnal.Application.Workspaces;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>A signed event from a product's own server. The signature covers the raw body, so it arrives unparsed.</summary>
public sealed record ReceiveMilestoneCommand(Guid KeyId, string Timestamp, string Signature, byte[] Payload) : IRequest<EventReceipt>;

public sealed class ReceiveMilestoneCommandHandler(IXygnalDbContext db, IAuthority authority, IDataProtectionProvider protection,
    TimeProvider clock) : IRequestHandler<ReceiveMilestoneCommand, EventReceipt>
{
    private static readonly JsonSerializerOptions Input = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 3, AllowDuplicateProperties = false,
        Converters = { new OffsetRequired() }
    };

    // The default converter silently interprets an offsetless date in the server's local zone.
    private sealed class OffsetRequired : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String || !reader.TryGetDateTimeOffset(out var date))
                throw new JsonException();
            var s = reader.GetString()!;
            if (s.EndsWith('Z') || s.Length >= 6 && s[^6] is '+' or '-' && s[^3] == ':') return date;
            throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
            => writer.WriteStringValue(value);
    }

    private static RuleException Denied() => new(401, "Invalid event signature or inactive event key.");

    public async Task<EventReceipt> Handle(ReceiveMilestoneCommand request, CancellationToken ct)
    {
        var (keyId, timestamp, signature, payload) = request;
        var now = clock.GetUtcNow();
        var seconds = now.ToUnixTimeSeconds();
        if (payload.Length is 0 or > 4096 || signature.Length != 64 || !signature.All(char.IsAsciiHexDigit) ||
            !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var sent) ||
            sent < seconds - 300 || sent > seconds + 300) throw Denied();
        var key = await db.EventKeys.AsNoTracking().SingleOrDefaultAsync(k => k.Id == keyId, ct) ?? throw Denied();
        string secret;
        try { secret = EventSecret.Read(protection, key); }
        catch (CryptographicException) { throw Denied(); }
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret));
        mac.AppendData(Encoding.UTF8.GetBytes(timestamp + "."));
        mac.AppendData(payload);
        if (!CryptographicOperations.FixedTimeEquals(mac.GetHashAndReset(), Convert.FromHexString(signature))) throw Denied();

        Milestone input;
        try { input = JsonSerializer.Deserialize<Milestone>(payload, Input) ?? throw new JsonException(); }
        catch (JsonException) { throw new RuleException(400, "Invalid milestone schema."); }
        MilestoneRules.Check(input, now);
        var actor = await authority.ResolveAsync(key.WorkspaceId, key.OwnerId, ct);
        if (actor is not { IsAdmin: true, IsDelegated: false } || actor.WorkspaceId != key.WorkspaceId ||
            actor.UserId != key.OwnerId) throw Denied();

        // Resolve authority before taking any lock. Serialize replay/usage/refund checks within
        // the workspace. Hold the key through commit so rotation cannot authorize a stale sender.
        await using var tx = await db.BeginWorkspaceWriteAsync(key.WorkspaceId, ct);
        await db.HoldEventKeyAsync(keyId, ct);
        if (!await db.EventKeys.AnyAsync(k => k.WorkspaceId == actor.WorkspaceId && k.Id == key.Id &&
            k.ProductId == key.ProductId && k.Revision == key.Revision, ct)) throw Denied();

        var digest = Hashing.Sha256Json(input);
        var events = db.ProductEvents.Where(e => e.WorkspaceId == key.WorkspaceId && e.ProductId == key.ProductId);
        var existing = await events.SingleOrDefaultAsync(e => e.EventId == input.EventId, ct);
        if (existing != null)
        {
            if (existing.Digest != digest) throw new RuleException(409, "Event ID reused with different contents.");
            return new EventReceipt(true);
        }

        var row = new ProductEvent
        {
            WorkspaceId = key.WorkspaceId, ProductId = key.ProductId, EventId = input.EventId, Digest = digest,
            Kind = input.Kind, OccurredAt = input.OccurredAt.ToUniversalTime(), SaleId = input.SaleId,
            AmountCents = input.AmountCents ?? 0
        };
        if (input.Kind == "refund")
        {
            var sale = await events.SingleOrDefaultAsync(e => e.EventId == input.SaleId && e.Kind == "sale", ct);
            if (sale == null) throw new RuleException(409, "Record the original sale before retrying this refund.");
            if (sale.OccurredAt > row.OccurredAt || sale.RefundedCents + row.AmountCents > sale.AmountCents)
                throw new RuleException(409, "Refund date or amount does not match the original sale.");
            sale.RefundedCents += row.AmountCents;
            sale.Revision++;
            row.LastLinkId = sale.LastLinkId;
            row.FirstLinkId = sale.FirstLinkId;
            row.Attribution = sale.Attribution;
        }
        else
        {
            var last = await EligibleLinkAsync(key, input.Reference, input.TouchedAt, row.OccurredAt, ct);
            var first = await EligibleLinkAsync(key, input.FirstReference, input.FirstTouchedAt, row.OccurredAt, ct);
            row.FirstLinkId = first ?? last;
            row.LastLinkId = last ?? first;
            row.Attribution = row.LastLinkId != null ? "campaign" : input.Reference == null ? "direct" : "unknown";
        }
        var month = now.Year * 100 + now.Month;
        var usage = await db.EventUsage.SingleOrDefaultAsync(u => u.WorkspaceId == key.WorkspaceId && u.Month == month, ct);
        if (usage == null)
        {
            usage = new EventUsage { WorkspaceId = key.WorkspaceId, Month = month };
            db.EventUsage.Add(usage);
        }
        actor.RequireRoom("events", (int)Math.Min(usage.Used, int.MaxValue));
        usage.Used++;
        db.ProductEvents.Add(row);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return new EventReceipt(false);
    }

    private Task<Guid?> EligibleLinkAsync(EventKey key, string? reference, DateTimeOffset? touchedAt,
        DateTimeOffset occurredAt, CancellationToken ct)
    {
        if (reference == null || touchedAt == null || touchedAt < occurredAt.AddDays(-30)) return Task.FromResult<Guid?>(null);
        var at = touchedAt.Value.ToUniversalTime();
        // Pilot sites transmit whole Unix seconds. A link may have been created later in
        // that same second, but never after the reported milestone.
        var latest = at.Ticks % TimeSpan.TicksPerSecond == 0 ? at.AddSeconds(1).AddMicroseconds(-1) : at;
        return db.CampaignLinks.Where(l => l.WorkspaceId == key.WorkspaceId && l.ProductId == key.ProductId &&
            l.Reference == reference && l.CreatedAt <= latest && l.CreatedAt <= occurredAt && l.DisabledAt == null)
            .Select(l => (Guid?)l.Id)
            .SingleOrDefaultAsync(ct);
    }
}
