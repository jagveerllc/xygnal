using Xygnal.Application.Actions;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

/// <summary>Which opportunities and evidence a person or an assistant may see. Every read goes through it.</summary>
public sealed class OpportunityAccess(IXygnalDbContext db, TimeProvider clock)
{
    internal static readonly string[] Statuses =
        ["all", "active", "new", "snoozed", "qualified", "waiting", "due", "dismissed", "closed"];

    /// <summary>How many days ahead a deadline is due soon.</summary>
    private const int DueDays = 14;

    /// <summary>How many days a qualified opportunity without an action is still shown after its deadline.</summary>
    private const int MissedDays = 7;

    internal IQueryable<Opportunity> Visible(Actor actor)
    {
        var now = clock.GetUtcNow();
        return db.Opportunities.Where(o => o.WorkspaceId == actor.WorkspaceId
            && o.Status != "withdrawn" && o.Status != "merged" && (!actor.IsDelegated || o.AllowExport)
            && (o.ExpiresAt == null || o.ExpiresAt > now));
    }

    /// <param name="kind">One of the directory's kinds, or <c>post</c> for the rest.</param>
    internal IQueryable<Opportunity> Filter(Actor actor, Guid? productId, string? status, string? kind)
    {
        var rows = Visible(actor);
        if (productId.HasValue) rows = rows.Where(o => o.ProductId == productId);
        if (!string.IsNullOrEmpty(kind)) rows = rows.Where(o => o.Kind == (kind == "post" ? null : kind));
        var now = clock.GetUtcNow();
        var today = Ranking.LocalDate(now, null);
        // What the ranking archived is under "all", with the reason. Nobody has to decide about it.
        var active = rows.Where(o => o.Status == "qualified" || (o.Status == "new" && o.Recommendation != "archive")
            || (o.Status == "snoozed" && o.SnoozeUntil <= now));
        var work = ActionAccess.Visible(db, actor, now).Where(w => !WorkItem.Stopped.Contains(w.Status));
        return status switch
        {
            null or "" or "all" => rows,
            "active" => active,
            "waiting" => rows.Where(o => o.Status == "qualified" && !(o.Deadline < today.AddDays(-MissedDays))
                && !work.Any(w => w.OpportunityId == o.Id)),
            "due" => active.Where(o => o.Deadline >= today && o.Deadline <= today.AddDays(DueDays)
                && !work.Any(w => w.OpportunityId == o.Id && WorkItem.Done.Contains(w.Status))),
            "new" => active.Where(o => o.Status != "qualified"),
            "snoozed" => rows.Where(o => o.Status == "snoozed" && o.SnoozeUntil > now),
            _ => rows.Where(o => o.Status == status)
        };
    }

    internal async Task<Opportunity> FindAsync(Actor actor, Guid id, CancellationToken ct) =>
        await Visible(actor).SingleOrDefaultAsync(o => o.Id == id, ct) ?? throw new RuleException(404, "Opportunity not found.");

    internal IQueryable<SignalView> Evidence(Actor actor, IQueryable<Opportunity> rows)
    {
        var sources = db.Sources.Where(x => x.WorkspaceId == actor.WorkspaceId);
        return from signal in db.Signals
               join source in sources on signal.SourceId equals source.Id
               join o in rows on signal.OpportunityId equals o.Id
               where signal.WorkspaceId == actor.WorkspaceId
               select new SignalView
               {
                   Id = signal.Id, SourceId = signal.SourceId, ProductId = signal.ProductId,
                   OpportunityId = o.Id, Title = signal.Title, Text = signal.Text, Url = signal.Url,
                   Deadline = signal.Deadline, SourceName = source.Name, ObservedAt = signal.ObservedAt,
                   PublishedAt = signal.PublishedAt, Revision = signal.Revision, Origin = signal.Origin
               };
    }

    internal async Task<OpportunityView> ViewAsync(Actor actor, Opportunity row, CancellationToken ct) =>
        (await ViewAsync(actor, [row], ct))[0];

    internal async Task<OpportunityView[]> ViewAsync(Actor actor, IReadOnlyList<Opportunity> rows, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        Guid?[] ids = [.. rows.Select(o => o.Id)];
        var work = (await ActionAccess.Visible(db, actor, now)
                .Where(w => ids.Contains(w.OpportunityId) && !WorkItem.Stopped.Contains(w.Status))
                .Select(w => new { w.OpportunityId, w.Status }).ToListAsync(ct))
            .ToLookup(w => w.OpportunityId, w => WorkItem.Done.Contains(w.Status));
        return [.. rows.Select(o =>
        {
            var view = OpportunityView.Of(o, Progress(o, [.. work[o.Id]], now));
            return o.Status == "snoozed" && o.SnoozeUntil <= now ? view with { Status = "new", SnoozeUntil = null } : view;
        })];
    }

    private static string? Progress(Opportunity o, bool[] finished, DateTimeOffset now)
    {
        var done = finished.Contains(true);
        if (!done && (o.Status == "qualified" || finished.Length > 0) && o.Deadline < Ranking.LocalDate(now, o.TimeZone)) return "missed";
        return finished.Contains(false) ? "planned" : done ? "done" : null;
    }
}

internal static class SearchRules
{
    public static IRuleBuilderOptionsConditions<T, string?> SearchText<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Text(0, 150, "Search");

    public static IRuleBuilderOptions<T, string?> OpportunityStatus<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(status => string.IsNullOrEmpty(status) || OpportunityAccess.Statuses.Contains(status))
            .WithMessage("Unknown opportunity status.");

    public static IRuleBuilderOptions<T, string?> OpportunityKind<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(kind => string.IsNullOrEmpty(kind) || kind == "post" || StarterDirectory.Kinds.Contains(kind))
            .WithMessage("Unknown kind of opportunity.");
}
