using Jagveer.Platform.Runtime.Accounts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xygnal.Application.Ai;
using Xygnal.Application.Discovery;
using Xygnal.Application.Workspaces;
using Xygnal.Domain.Discovery;

namespace Xygnal.Infrastructure.Discovery;

/// <summary>
/// Lets the AI model judge the posts that feeds, pages and the directory brought in, a batch for one product per pass. The
/// workspace's usage pays. The words decide until a post is judged, and as long as the model can't be asked
/// (<see cref="Ranking"/>).
/// </summary>
public sealed class PostMatching(XygnalDbContext db, Ingestion ingestion, IPostJudge judge, IAuthority authority, IUsageMeter meter,
    AiModels models, IOptions<AiLimits> limits, TimeProvider clock, ILogger<PostMatching> log) : IPass
{
    internal const int Batch = 20;

    /// <summary>What is held for a batch's input. Ordinary posts take a third of it.</summary>
    private const int InputAllowance = 12_000;
    private const int TextLength = 1500;

    /// <summary>How many kept and how many dismissed posts the model is told about.</summary>
    private const int Decisions = 6;

    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        if (!models.Enabled || !limits.Value.MatchPosts) return false;
        var now = clock.GetUtcNow();
        var product = await db.Products.AsNoTracking().Where(p => (p.MatchAfter == null || p.MatchAfter <= now)
                && Waiting().Any(o => o.WorkspaceId == p.WorkspaceId && o.ProductId == p.Id))
            .OrderBy(p => p.MatchAfter).ThenBy(p => p.Id).FirstOrDefaultAsync(ct);
        if (product == null) return false;
        try { await MatchAsync(product, ct); }
        catch (Exception e) when (!ct.IsCancellationRequested) { await PauseAsync(product, e, ct); }
        return true;
    }

    private IQueryable<Opportunity> Waiting() => db.Opportunities.Where(o => o.Unjudged
        && (o.Status == "new" || o.Status == "qualified" || o.Status == "snoozed"));

    private async Task MatchAsync(Product product, CancellationToken ct)
    {
        var payer = await PayerAsync(product, ct);
        var model = models.Default;
        var most = model.Reserve(InputAllowance, PostJudge.OutputAllowance);
        Decision[] earlier = [.. await DecisionsAsync(product, "qualified", ct), .. await DecisionsAsync(product, "dismissed", ct)];
        // Before any post is taken: what is refused before the model is asked doesn't count toward the day.
        // Leaving this method charges what was used, or nothing without an answer that can be read.
        await using var hold = await meter.ReserveAsync(payer.ExternalId, payer.Subject, "ai_tokens", most, $"matching-{Guid.NewGuid():N}", ct);
        var batch = await TakeAsync(product, payer.Plan.UsageUnlimited ? int.MaxValue : limits.Value.DailyPosts, ct);
        if (batch.Length == 0) return;
        Judgement answer;
        try
        {
            answer = await judge.JudgeAsync(product, earlier, [.. batch.Select(o => new Post(o.Title, SubscriptionParser.Cut(o.Text, TextLength)))], model, ct);
            if (answer.Leads != null) hold.Use(Math.Min(model.Weigh(answer.Usage) ?? most, most));
        }
        catch
        {
            await PutBackAsync(product, batch);
            throw;
        }
        // Asking the same again would probably end the same, and the provider charges for each try.
        if (answer.Leads == null) log.LogWarning("An answer about {Posts} posts couldn't be read. The words decide for them, and nobody is charged", batch.Length);
        else await StoreAsync(product, batch, answer.Leads, ct);
    }

    /// <summary>The newest posts that people decided about. Only what the model read before is among them.</summary>
    private async Task<List<Decision>> DecisionsAsync(Product product, string status, CancellationToken ct) =>
        await db.Opportunities.Where(o => o.WorkspaceId == product.WorkspaceId && o.ProductId == product.Id && o.JudgedAt != null && o.Status == status)
            .OrderByDescending(o => o.UpdatedAt).Take(Decisions).Select(o => new Decision(o.Title, status == "qualified")).ToListAsync(ct);

    /// <summary>Accounts wants to know for whom: whoever connected one of the product's sources last and may still use AI.</summary>
    private async Task<Actor> PayerAsync(Product product, CancellationToken ct)
    {
        var sources = await db.Sources.AsNoTracking().Where(s => s.WorkspaceId == product.WorkspaceId && s.ProductId == product.Id)
            .OrderByDescending(s => s.AuthorizedAt).ToListAsync(ct);
        foreach (var author in sources.Where(s => SourceRules.IsFetched(s.Kind)).Select(s => s.AuthorId).Distinct())
        {
            if (await authority.ResolveAsync(product.WorkspaceId, author, ct) is not { IsMember: true } actor) continue;
            actor.Plan.RequireFeature("ai");
            return actor;
        }
        throw new RuleException(403, "Nobody who connected a source of this product can use AI here anymore.");
    }

    /// <summary>
    /// Takes the newest posts off the list before anything is asked, so that no other worker asks for them too. A post whose
    /// evidence changes meanwhile comes back on the list by itself.
    /// </summary>
    /// <param name="daily">How many the workspace may have judged today.</param>
    private async Task<Opportunity[]> TakeAsync(Product product, int daily, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.BeginWorkspaceWriteAsync(product.WorkspaceId, ct);
        var now = clock.GetUtcNow();
        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var day = DateOnly.FromDateTime(now.UtcDateTime);
        var usage = await db.PostJudgementDays.SingleOrDefaultAsync(r => r.WorkspaceId == product.WorkspaceId && r.Day == day, ct);
        var left = daily - (usage?.Count ?? 0);
        if (left <= 0) throw new RateLimitedException(today.AddDays(1) - now);
        var batch = await Waiting().Where(o => o.WorkspaceId == product.WorkspaceId && o.ProductId == product.Id)
            .OrderByDescending(o => o.UpdatedAt).ThenBy(o => o.Id).Take(Math.Min(Batch, left)).ToArrayAsync(ct);
        if (batch.Length == 0) return batch;
        // Claim slots with the posts under the same workspace lock, before contacting a provider.
        // Neither a later edit nor a deleted product can give those slots back.
        if (usage == null)
        {
            usage = new Xygnal.Domain.Ai.PostJudgementDay { WorkspaceId = product.WorkspaceId, Day = day };
            db.PostJudgementDays.Add(usage);
        }
        usage.Count += batch.Length;
        foreach (var o in batch) (o.Unjudged, o.JudgedAt) = (false, now);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return batch;
    }

    private Task PutBackAsync(Product product, Opportunity[] batch) => ChangeAsync(product, batch, worked: false, o =>
    {
        (o.Unjudged, o.JudgedAt) = (true, null);
        return Task.CompletedTask;
    }, CancellationToken.None);

    private Task StoreAsync(Product product, Opportunity[] batch, IReadOnlyDictionary<int, Lead> leads, CancellationToken ct)
    {
        var verdicts = batch.Select((o, i) => (o.Id, Lead: leads.GetValueOrDefault(i))).ToDictionary(v => v.Id, v => v.Lead);
        // The revision stays: what people see of the evidence is the same, so a decision they are making still counts.
        return ChangeAsync(product, batch, worked: true, o =>
        {
            (o.Fit, o.FitReason) = (verdicts[o.Id]?.Fit ?? 0, verdicts[o.Id]?.Reason);
            return ingestion.RecalculateAsync(o, ct);
        }, ct);
    }

    /// <summary>Changes those of the batch that are still as they were asked about.</summary>
    private async Task ChangeAsync(Product product, Opportunity[] batch, bool worked, Func<Opportunity, Task> change, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.BeginWorkspaceWriteAsync(product.WorkspaceId, ct);
        var ids = batch.Select(o => o.Id).ToArray();
        foreach (var o in await db.Opportunities.Where(o => o.WorkspaceId == product.WorkspaceId && ids.Contains(o.Id)
            && !o.Unjudged && o.Status != "withdrawn" && o.Status != "merged").ToListAsync(ct)) await change(o);
        if (worked && product.MatchAfter != null && await db.Products.SingleOrDefaultAsync(p => p.Id == product.Id, ct) is { } current)
            (current.MatchAfter, current.MatchProblem) = (null, null);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
    }

    /// <summary>Leaves the product alone for a while. A reason that people can do something about is shown to them.</summary>
    private async Task PauseAsync(Product product, Exception reason, CancellationToken ct)
    {
        var (wait, problem) = reason switch
        {
            RateLimitedException { RetryAfter: { } tomorrow } limited => (tomorrow, limited.Code),
            ProblemException { Status: < 500 } refused => (TimeSpan.FromHours(1), refused.Code),
            _ => (TimeSpan.FromMinutes(10), null)
        };
        if (problem == null) log.LogWarning("Posts couldn't be matched ({Failure}). Trying again in {Wait}", reason.GetType().Name, wait);
        db.ChangeTracker.Clear();
        await using var tx = await db.BeginWorkspaceWriteAsync(product.WorkspaceId, ct);
        if (await db.Products.SingleOrDefaultAsync(p => p.WorkspaceId == product.WorkspaceId && p.Id == product.Id, ct) is not { } current) return;
        (current.MatchAfter, current.MatchProblem) = (clock.GetUtcNow() + wait, problem);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
    }
}
