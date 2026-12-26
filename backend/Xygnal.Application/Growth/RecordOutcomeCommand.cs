using Xygnal.Application.Actions;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>
/// A result that a person or an assistant reports for an action. Repeating a request records it once. A person can also
/// replace an earlier one, which then no longer counts.
/// </summary>
public sealed record RecordOutcomeCommand(Actor Actor, OutcomeRequest Input) : IRequest<OutcomeReceipt>;

public sealed class RecordOutcomeCommandValidator : AbstractValidator<RecordOutcomeCommand>
{
    private const long MaxCents = 100_000_000_000;
    internal static readonly string[] Kinds =
        ["submitted", "accepted", "declined", "reply", "visit", "signup", "activation", "sale", "refund", "other"];

    public RecordOutcomeCommandValidator(TimeProvider clock)
    {
        RuleFor(x => x.Input.Note).Text(0, 500, "Note");
        RuleFor(x => x.Input).Must(input =>
        {
            var now = clock.GetUtcNow();
            var paid = input.Kind is "sale" or "refund";
            return input.IdempotencyKey != Guid.Empty && input.ActionId != Guid.Empty && Kinds.Contains(input.Kind) &&
                input.Count is >= 1 and <= 1_000_000 && input.Minutes is >= 0 and <= 525_600 &&
                input.SpendCents is >= 0 and <= MaxCents && input.RevenueCents is >= 0 and <= MaxCents &&
                paid == (input.RevenueCents > 0) &&
                !(input.OccurredAt > now.AddMinutes(5)) && !(input.OccurredAt < now.AddYears(-5));
        })
        .WithName("Input").WithMessage("Check the outcome, count, date, and nonnegative amounts in USD cents.");
    }
}

public sealed class RecordOutcomeCommandHandler(IXygnalDbContext db, TimeProvider clock)
    : IRequestHandler<RecordOutcomeCommand, OutcomeReceipt>
{
    public async Task<OutcomeReceipt> Handle(RecordOutcomeCommand request, CancellationToken ct)
    {
        var (actor, input) = request;
        Rules.Require(actor.IsMember && actor.Allows("outcomes"), "Workspace members with outcomes access can record a result.");
        var now = clock.GetUtcNow();
        var action = await ActionAccess.Visible(db, actor, now).Where(a => a.Id == input.ActionId)
            .Select(a => new { a.ProductId, a.Id }).SingleOrDefaultAsync(ct)
            ?? throw new RuleException(404, "Action not found.");

        var digest = Hashing.Sha256Json(input);
        var existing = await db.ManualOutcomes.SingleOrDefaultAsync(o =>
            o.WorkspaceId == actor.WorkspaceId && o.IdempotencyKey == input.IdempotencyKey, ct);
        if (existing != null)
        {
            if (existing.Digest != digest || existing.ActorId != actor.UserId)
                throw new RuleException(409, "That outcome reference was already used.");
            return new OutcomeReceipt(action.Id, input.IdempotencyKey, true);
        }
        if (input.Replaces is { } replaced)
        {
            Rules.Require(!actor.IsDelegated, "Sign in to correct a result.");
            var earlier = await OutcomeAccess.GetAsync(db, actor, replaced, now, ct);
            earlier.ReplacedAt = now;
            earlier.ReplacedBy = input.IdempotencyKey;
        }
        db.ManualOutcomes.Add(new ManualOutcome
        {
            WorkspaceId = actor.WorkspaceId, ProductId = action.ProductId, IdempotencyKey = input.IdempotencyKey,
            ActionId = action.Id, ActorId = actor.UserId, Kind = input.Kind, Count = input.Count, Minutes = input.Minutes,
            SpendCents = input.SpendCents, RevenueCents = input.Kind == "refund" ? -input.RevenueCents : input.RevenueCents,
            OccurredAt = input.OccurredAt?.ToUniversalTime() ?? now, Digest = digest,
            Note = Rules.Clean(input.Note), CreatedAt = now
        });
        await db.SaveChangesAsync(ct);
        return new OutcomeReceipt(action.Id, input.IdempotencyKey, false);
    }
}
