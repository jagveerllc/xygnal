using System.Net;
using Jagveer.Platform.Runtime.Outbound;
using Xygnal.Application.Discovery;
using Xygnal.Application.Members;
using Xygnal.Application.Workspaces;
using Xygnal.Domain.Discovery;

namespace Xygnal.Infrastructure.Discovery;

/// <summary>
/// Refreshes feeds, pages and the directory on their schedule, one per pass, and reopens snoozed opportunities. Several passes run at
/// once, and a lease keeps two from reading the same source. No database connection is held while the site answers.
/// </summary>
public sealed class DiscoveryScheduler(XygnalDbContext db, Ingestion ingestion, SubscriptionClient client, ConferenceList conferences,
    IAuthority authority, TeamNews news, TimeProvider clock) : IPass
{
    /// <summary>The attempt that fails after about 17 hours, when the workspace's channel is told.</summary>
    internal const int StoppedAfter = 10;

    /// <summary>The wait while Accounts can't say what the source's author may do.</summary>
    private static readonly TimeSpan AskAgain = TimeSpan.FromMinutes(5);

    private DateTimeOffset Now => clock.GetUtcNow();

    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var now = Now;
        var expired = await db.Sources.Where(s => s.ExpiresAt <= now).OrderBy(s => s.ExpiresAt).FirstOrDefaultAsync(ct);
        if (expired != null)
        {
            await using var removal = await db.BeginWorkspaceWriteAsync(expired.WorkspaceId, ct);
            await ingestion.RemoveAsync(expired, ct);
            await db.SaveChangesAsync(ct);
            if (removal != null) await removal.CommitAsync(ct);
            return true;
        }
        var source = await db.Sources.Where(s => s.NextRunAt <= now && s.Status != "paused" &&
                (s.LeaseUntil == null || s.LeaseUntil <= now))
            .OrderBy(s => s.NextRunAt).ThenBy(s => s.Id).FirstOrDefaultAsync(ct);
        if (source == null) return await ReevaluateAsync(now, ct);
        // Whoever read it last never finished: the source took longer than its lease, or stopped the worker. That is a failure
        // like any other, so one that always does it waits longer each time.
        var unfinished = source.LeaseUntil != null;
        var lease = Guid.NewGuid();
        source.Lease = lease;
        source.LeaseUntil = now.AddMinutes(2);
        source.Revision++;
        await db.SaveChangesAsync(ct);
        var revision = source.Revision;

        FetchResult? page = null;
        (List<Observation> Items, List<RowError> Errors)? parsed = null;
        string? denied = null;
        int? interval = null;
        var later = false;
        try
        {
            var actor = await AuthorizedAsync(source, ct);
            if (actor == null) denied = source.Message;
            else if (!unfinished)
            {
                interval = SourceRules.Interval(actor, source.Kind);
                if (await DeferAsync(source, interval.Value, ct)) return true;
                if (source.Kind == "directory") parsed = ([.. StarterDirectory.Rows(await conferences.CurrentAsync(ct), Now)], []);
                else page = await client.FetchAsync(source, ct);
                if (page?.Status == HttpStatusCode.OK) parsed = SubscriptionParser.Parse(source, page.Body, Now);
                actor = await AuthorizedAsync(source, ct);
                if (actor == null) denied = source.Message;
                else
                {
                    interval = SourceRules.Interval(actor, source.Kind);
                    // A downgrade may have changed the schedule while the fetch was in flight.
                    // Defer without committing the response or advancing its cursor.
                    if (await DeferAsync(source, interval.Value, ct)) return true;
                }
            }
        }
        // Nothing is wrong with the source, and the next answer is about its author as well.
        catch (AccountsUnavailableException) { later = true; }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is OutboundException or InvalidDataException or ProblemException or OperationCanceledException
            or ArgumentException or FormatException)
        {
            // Retry without retaining provider text, URLs, exception messages or partial cursors.
            // The final authorization check can fail *after* parsing. Discard the rows
            // as well as the cursor, even when a partial feed would not need the ETag.
            page = null;
            parsed = null;
        }

        db.ChangeTracker.Clear();
        await using var tx = await db.BeginWorkspaceWriteAsync(source.WorkspaceId, ct);
        var current = await db.Sources.SingleOrDefaultAsync(s => s.WorkspaceId == source.WorkspaceId &&
            s.Id == source.Id && s.Lease == lease, ct);
        if (current == null || current.LeaseUntil <= Now || current.ExpiresAt <= Now) return true;
        // A settings edit invalidates the fetched rows and cursor. Release our own lease
        // so the next pass doesn't count the discarded response as a crashed fetch.
        if (later || current.Revision != revision)
        {
            current.NextRunAt = Now + AskAgain;
            Finish(current);
            await db.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);
            return true;
        }
        if (interval.HasValue) current.IntervalHours = interval.Value;
        if (denied != null || page?.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            SourceRules.Pause(current, denied ?? "The site refused access. Check that the address is still public before you resume.");
        else if (page?.Status == HttpStatusCode.Gone)
            SourceRules.Pause(current, "The site says that this address is gone for good. Delete the source, or resume it if the site was wrong.");
        else if (page?.Status == HttpStatusCode.NotModified || parsed.HasValue)
        {
            if (parsed.HasValue)
            {
                var product = await db.Products.SingleAsync(p => p.WorkspaceId == current.WorkspaceId && p.Id == current.ProductId, ct);
                await ingestion.IngestAsync(product, current, parsed.Value.Items, parsed.Value.Errors, false, ct);
                if (parsed.Value.Errors.Count == 0)
                {
                    current.ETag = page?.ETag;
                    current.ModifiedAt = page?.ModifiedAt;
                }
                else
                {
                    current.ETag = null;
                    current.ModifiedAt = null;
                }
            }
            else
            {
                current.LastSuccessAt = Now;
                current.Message = null;
                current.Status = "ready";
            }
            current.NextRunAt = Now.AddHours(current.IntervalHours);
            current.Failures = 0;
        }
        else
        {
            current.Status = "failed";
            current.Message = "Refresh failed. Check the location and format. Retrying automatically.";
            var delay = TimeSpan.FromMinutes(Math.Min(1440, Math.Pow(2, Math.Min(++current.Failures, 10))))
                + TimeSpan.FromSeconds(Random.Shared.Next(60));
            if (page?.RetryAfter > delay) delay = page.RetryAfter.Value;
            current.NextRunAt = delay > TimeSpan.FromDays(366) ? DateTimeOffset.MaxValue : Now.Add(delay);
        }
        if (current.LeaseUntil <= Now || current.ExpiresAt <= Now) return true;
        if (current.Status == "paused" || current.Failures == StoppedAfter)
            await news.TellAsync(current.ProductId, TeamNews.Source, $"{current.Name} stopped working", $"sources?productId={current.ProductId}", current.Message,
                new { SourceId = current.Id, current.ProductId }, ct);
        Finish(current);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// The admin who connected the source, as they are now. Null when it can't run, and its message says why.
    /// </summary>
    private async Task<Actor?> AuthorizedAsync(Source source, CancellationToken ct)
    {
        var actor = await authority.ResolveAsync(source.WorkspaceId, source.AuthorId, ct);
        if (actor is { IsAdmin: true } && actor.WorkspaceId == source.WorkspaceId && actor.UserId == source.AuthorId)
            return await SourceRules.KeepWithinPlanAsync(db, actor, source, ct) ? actor : null;
        SourceRules.Pause(source, "The person who connected this source can't manage it anymore. Resume it to take it over.");
        return null;
    }

    /// <summary>Puts it off when the plan makes it wait longer. The directory can be read at any time: it is a file.</summary>
    private async Task<bool> DeferAsync(Source source, int hours, CancellationToken ct)
    {
        if (source.Kind == "directory" || source.LastSuccessAt?.AddHours(hours) is not { } next || next <= Now) return false;
        (source.NextRunAt, source.IntervalHours) = (next, hours);
        Finish(source);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static void Finish(Source source)
    {
        source.Lease = null;
        source.LeaseUntil = null;
        source.Revision++;
    }

    // Deadlines pass, evidence gets old and reminders come due even when no remote source has changed.
    private async Task<bool> ReevaluateAsync(DateTimeOffset now, CancellationToken ct)
    {
        var date = DateOnly.FromDateTime(now.UtcDateTime);
        var yesterday = date.AddDays(-1);
        var active = db.Opportunities.Where(o => o.Status != "withdrawn" && o.Status != "merged");
        // A verified local date can only differ from UTC on the two boundary days.
        // Filter those days before taking a batch so pending deadlines cannot starve others.
        var zones = await active.Where(o => o.TimeZone != null && o.Recommendation != "archive"
            && (o.Deadline == date || o.Deadline == yesterday)).Select(o => o.TimeZone!).Distinct().ToListAsync(ct);
        var ahead = zones.Where(z => Ranking.LocalDate(now, z) > date).ToArray();
        var behind = zones.Where(z => Ranking.LocalDate(now, z) < date).ToArray();
        var due = await active.Where(o => o.SnoozeUntil <= now || o.Recommendation != "archive" &&
            (o.Deadline < yesterday || o.Deadline == yesterday && (o.TimeZone == null || !behind.Contains(o.TimeZone))
             || o.Deadline == date && o.TimeZone != null && ahead.Contains(o.TimeZone) || o.StaleAt <= now))
            .OrderBy(o => o.Id).Take(50).ToListAsync(ct);
        foreach (var o in due)
        {
            if (o.SnoozeUntil <= now)
            {
                o.Status = "new";
                o.SnoozeUntil = null;
            }
            await ingestion.RecalculateAsync(o, ct);
            o.UpdatedAt = now;
            o.Revision++;
        }
        if (due.Count > 0) await db.SaveChangesAsync(ct);
        return due.Count > 0;
    }
}
