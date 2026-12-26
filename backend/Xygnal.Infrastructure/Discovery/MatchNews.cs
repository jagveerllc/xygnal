using System.Globalization;
using Jagveer.Platform.Runtime.Channels;
using Microsoft.Extensions.Options;
using Xygnal.Application.Ai;
using Xygnal.Application.Discovery;
using Xygnal.Application.Members;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;

namespace Xygnal.Infrastructure.Discovery;

/// <summary>
/// Tells a workspace's channel about new matches that fit well and about deadlines that are near, each of them once. It takes
/// one product per pass.
/// </summary>
public sealed class MatchNews(XygnalDbContext db, TeamNews news, AiModels models, IOptions<AiLimits> limits, TimeProvider clock) : IPass
{
    private const int DaysAhead = 3;

    /// <summary>How many new matches get a post of their own. One more post counts the rest.</summary>
    internal const int Posts = 5;

    /// <summary>Longer than the AI model takes for the posts that were given to it.</summary>
    private static readonly TimeSpan Judging = TimeSpan.FromMinutes(5);

    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking().Where(p => !p.IsSample
                && (New().Any(o => o.ProductId == p.Id) || Due().Any(o => o.ProductId == p.Id)))
            .OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        if (product == null) return false;

        await using var tx = await db.BeginWorkspaceWriteAsync(product.WorkspaceId, ct);
        var found = await New().Where(o => o.ProductId == product.Id).OrderByDescending(o => o.Score).ThenBy(o => o.Id).ToListAsync(ct);
        foreach (var o in found) o.Announced = true;
        foreach (var o in found.Take(Posts))
            await TellAsync(o, TeamNews.Match, o.AllowExport ? $"New match: {o.Title}" : $"New match {TeamNews.Internal}", o.Reason, ct);
        if (found.Count > Posts)
            await news.TellAsync(product.Id, TeamNews.Match, $"New matches: {found.Count - Posts} more", $"explore?status=new&productId={product.Id}", null,
                new { ProductId = product.Id, More = found.Count - Posts }, ct);

        foreach (var o in await Due().Where(o => o.ProductId == product.Id).OrderBy(o => o.Deadline).ThenBy(o => o.Id).ToListAsync(ct))
        {
            o.RemindedOf = o.Deadline;
            await TellAsync(o, TeamNews.Deadline, $"Deadline {Day(o.Deadline!.Value)}: {(o.AllowExport ? o.Title : $"a match {TeamNews.Internal}")}", o.NextStep, ct);
        }
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return true;
    }

    private Task TellAsync(Opportunity o, string about, string text, string detail, CancellationToken ct) =>
        news.TellAsync(o.ProductId, about, text, $"explore?id={o.Id}", o.AllowExport ? detail : null,
            new { MatchId = o.Id, o.ProductId, Link = o.AllowExport ? o.Url : null, o.Deadline }, ct);

    private string Day(DateOnly day) => (day.DayNumber - Ranking.LocalDate(clock.GetUtcNow(), null).DayNumber) switch
    {
        <= 0 => "today",
        1 => "tomorrow",
        _ => "on " + day.ToString("d MMMM", CultureInfo.InvariantCulture)
    };

    /// <summary>
    /// What came in since the channel was set up the way it is. As long as the AI model may still say what a post is, it isn't
    /// news, except when the workspace can't use AI now: the words decide then.
    /// </summary>
    private IQueryable<Opportunity> New()
    {
        var (now, judges) = (clock.GetUtcNow(), models.Enabled && limits.Value.MatchPosts);
        var started = now - Judging;
        return from o in db.Opportunities
               join c in db.Set<Channel>() on o.WorkspaceId equals c.OwnerId
               where c.Enabled && c.Events.Contains(TeamNews.Match) && o.FoundAt >= c.ChangedAt
                   && !o.Announced && o.Status == "new" && o.Recommendation == "act" && (o.ExpiresAt == null || o.ExpiresAt > now)
                   && !(judges && (o.Unjudged && db.Products.Any(p => p.Id == o.ProductId && p.MatchProblem == null)
                       || o.Fit == null && o.JudgedAt > started))
               select o;
    }

    /// <summary>What people keep and nobody has finished.</summary>
    private IQueryable<Opportunity> Due()
    {
        var now = clock.GetUtcNow();
        var today = Ranking.LocalDate(now, null);
        var last = today.AddDays(DaysAhead);
        return from o in db.Opportunities
               join c in db.Set<Channel>() on o.WorkspaceId equals c.OwnerId
               where c.Enabled && c.Events.Contains(TeamNews.Deadline)
                   && o.Status == "qualified" && o.Deadline >= today && o.Deadline <= last && (o.RemindedOf == null || o.RemindedOf != o.Deadline)
                   && (o.ExpiresAt == null || o.ExpiresAt > now)
                   && !db.WorkItems.Any(w => w.OpportunityId == o.Id && WorkItem.Done.Contains(w.Status))
               select o;
    }
}
