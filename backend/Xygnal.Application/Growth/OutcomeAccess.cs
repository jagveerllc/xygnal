using Xygnal.Application.Actions;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

internal static class OutcomeAccess
{
    /// <summary>The reported result while it counts.</summary>
    public static async Task<ManualOutcome> GetAsync(IXygnalDbContext db, Actor actor, Guid id, DateTimeOffset now, CancellationToken ct)
    {
        var visible = ActionAccess.Visible(db, actor, now);
        var outcome = await db.ManualOutcomes.SingleOrDefaultAsync(o => o.WorkspaceId == actor.WorkspaceId
            && o.IdempotencyKey == id && visible.Any(a => a.Id == o.ActionId), ct) ?? throw new RuleException(404, "Result not found.");
        if (outcome.ReplacedAt != null) throw new RuleException(409, "Someone already corrected or removed this result.");
        return outcome;
    }
}
