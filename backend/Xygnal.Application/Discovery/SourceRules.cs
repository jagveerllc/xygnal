using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

/// <summary>What the source requests, the feedback endpoint and the scheduler share about sources.</summary>
internal static class SourceRules
{
    public static Source New(Actor actor, Product product, string kind, DateTimeOffset now, string? name = null,
        string? url = null, bool export = true, int? retentionDays = null)
    {
        var fetched = IsFetched(kind) && !product.IsSample;
        return new()
        {
            WorkspaceId = actor.WorkspaceId, ProductId = product.Id, AuthorId = actor.UserId,
            Key = Hashing.Sha256(kind + ":" + url), Kind = kind, Url = url, AuthorizedAt = now,
            Name = name ?? kind switch
            {
                "manual" => "Workspace observations",
                "feedback" => "Product feedback",
                "directory" => "Starter directory",
                _ => new Uri(url!).Host
            },
            ExpiresAt = retentionDays.HasValue ? now.AddDays(retentionDays.Value) : null,
            AllowExport = export, IntervalHours = fetched ? Interval(actor, kind) : 0,
            NextRunAt = fetched ? now : null, Status = fetched ? "pending" : "ready"
        };
    }

    /// <summary>
    /// Whether the worker refreshes it. What it brings in is public already, unlike what people type, import or send to the
    /// feedback address.
    /// </summary>
    public static bool IsFetched(string kind) => kind is "feed" or "page" or "directory";

    /// <summary>The hours between two refreshes: a week for the directory, and what the plan says for the others.</summary>
    public static int Interval(Actor actor, string kind) => kind == "directory" ? 7 * 24 : actor.Plan.Limit("source_interval_hours") is >= 1 and <= 720 and var hours
        ? hours : throw new RuleException(403, "Missing source schedule.");

    /// <summary>What counts toward the plan's sources: connections that aren't paused, except those of a sample product.</summary>
    private static IQueryable<Source> Running(IXygnalDbContext db, Guid workspaceId) =>
        db.Sources.Where(s => s.WorkspaceId == workspaceId && s.Kind != "manual" && s.Status != "paused" &&
            db.Products.Any(p => p.WorkspaceId == workspaceId && p.Id == s.ProductId && !p.IsSample));

    /// <summary>Refuses to start one more connection than the plan runs at once.</summary>
    public static async Task RequireSlotAsync(IXygnalDbContext db, Actor actor, CancellationToken ct)
    {
        actor.RequireRoom("sources", await Running(db, actor.WorkspaceId).CountAsync(ct));
    }

    /// <summary>
    /// Whether the plan still covers a running connection. After a downgrade the oldest ones keep running. A connection
    /// that no longer fits is paused, with the reason, and the caller saves.
    /// </summary>
    public static async Task<bool> KeepWithinPlanAsync(IXygnalDbContext db, Actor actor, Source source, CancellationToken ct)
    {
        if (actor.Plan.Limit("sources") is not { } limit || await Running(db, source.WorkspaceId).OrderBy(s => s.AuthorizedAt).ThenBy(s => s.Id).Take(limit)
            .AnyAsync(s => s.Id == source.Id, ct)) return true;
        Pause(source, limit == 0 ? "This workspace's plan doesn't include connected sources."
            : $"This workspace's plan runs {limit} {(limit == 1 ? "source" : "sources")} at once, the oldest first. " +
                "Pause another one before you resume this one.");
        return false;
    }

    public static void Pause(Source source, string reason)
    {
        source.Status = "paused";
        // Keep the provider's retry deadline even while paused.
        if (source.Failures == 0) source.NextRunAt = null;
        source.Message = reason;
    }

    /// <summary>Gives a feedback source a new signing secret. This is the only time that it can be read.</summary>
    public static string NewSecret(IDataProtectionProvider protection, Source source)
    {
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        source.ProtectedSecret = Protector(protection, source).Protect(secret);
        return secret;
    }

    /// <summary>A feedback source's signing secret, or null when there is none or this installation can't read it anymore.</summary>
    public static string? Secret(IDataProtectionProvider protection, Source source)
    {
        try { return source.ProtectedSecret is { } secret ? Protector(protection, source).Unprotect(secret) : null; }
        catch (CryptographicException) { return null; }
    }

    private static IDataProtector Protector(IDataProtectionProvider protection, Source source) =>
        protection.CreateProtector("Xygnal.Feedback.v1", source.WorkspaceId.ToString(), source.Id.ToString());

    public static SourceView View(Source s, Actor actor, DateTimeOffset now, string? secret = null) =>
        new(s.Id, s.ProductId, s.Kind, s.Name, actor.IsDelegated ? null : s.Url,
            s.ExpiresAt <= now ? "expired" : s.Status, s.LastSuccessAt, s.NextRunAt, s.Message, s.ItemCount,
            s.Revision, s.AllowExport, s.ExpiresAt, s.IntervalHours, secret);
}
