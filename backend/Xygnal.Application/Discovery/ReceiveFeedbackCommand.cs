using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Xygnal.Application.Workspaces;
using Xygnal.Application.Products;

namespace Xygnal.Application.Discovery;

/// <summary>An event that a product's own server signed with its feedback source's secret.</summary>
public sealed record ReceiveFeedbackCommand(Guid WorkspaceId, Guid SourceId, long Timestamp, string Signature, byte[] Payload)
    : IRequest;

public sealed class ReceiveFeedbackCommandHandler(IXygnalDbContext db, Ingestion ingestion, IAuthority authority,
    IDataProtectionProvider protection, TimeProvider clock) : IRequestHandler<ReceiveFeedbackCommand>
{
    private sealed record FeedbackEvent(Guid EventId, string Title, string? Text, string? Url);

    private static RuleException Invalid() => new(401, "Invalid feedback signature.");

    public async Task Handle(ReceiveFeedbackCommand request, CancellationToken ct)
    {
        var (workspaceId, id, timestamp, signature, payload) = request;
        var now = clock.GetUtcNow();
        var seconds = now.ToUnixTimeSeconds();
        if (signature.Length != 64 || timestamp < seconds - 300 || timestamp > seconds + 300 || payload.Length > 16_384)
            throw Invalid();
        var source = await db.Sources.SingleOrDefaultAsync(s => s.WorkspaceId == workspaceId &&
            s.Id == id && s.Kind == "feedback", ct);
        if (source == null || source.Status == "paused" || source.ExpiresAt <= now) throw Invalid();
        var secret = SourceRules.Secret(protection, source) ?? throw Invalid();
        byte[] provided;
        try { provided = Convert.FromHexString(signature); }
        catch (FormatException) { throw Invalid(); }
        if (!CryptographicOperations.FixedTimeEquals(provided, HMACSHA256.HashData(Convert.FromHexString(secret),
            Encoding.UTF8.GetBytes($"{timestamp}.").Concat(payload).ToArray())))
            throw Invalid();
        var actor = await authority.ResolveAsync(source.WorkspaceId, source.AuthorId, ct);
        Rules.Require(actor is { IsAdmin: true } && actor.WorkspaceId == workspaceId && actor.UserId == source.AuthorId);
        FeedbackEvent? body;
        try { body = JsonSerializer.Deserialize<FeedbackEvent>(payload, JsonSerializerOptions.Web); }
        catch (JsonException) { throw new RuleException(400, "Invalid feedback format."); }
        if (body == null || body.EventId == Guid.Empty) throw new RuleException(400, "An event UUID is required.");
        var row = ObservationReader.Validate(new(body.Title, body.Text, body.Url, Key: body.EventId.ToString()), now);

        // One event at a time, because each changes the source and can change the same opportunity.
        await using var tx = await db.BeginWorkspaceWriteAsync(workspaceId, ct);
        await db.Entry(source).ReloadAsync(ct);
        // Whoever paused the source or gave it a new secret meanwhile has ended what the old one signed.
        if (db.Entry(source).State == EntityState.Detached || source.Status == "paused" || source.ExpiresAt <= clock.GetUtcNow()
            || SourceRules.Secret(protection, source) != secret) throw Invalid();
        var fits = await SourceRules.KeepWithinPlanAsync(db, actor, source, ct);
        if (fits)
            await ingestion.IngestAsync(await db.Products.GetAsync(workspaceId, source.ProductId, ct), source, [row], [], false, ct);
        else
            source.Revision++;
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        Rules.Require(fits, "The workspace's plan doesn't cover this source.");
    }
}
