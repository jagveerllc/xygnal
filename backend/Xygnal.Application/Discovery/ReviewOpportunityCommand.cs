using Xygnal.Application.Members;
using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

public sealed record ReviewOpportunityCommand(Actor Actor, Guid Id, Review Input) : IRequest<OpportunityView>;

public sealed class ReviewOpportunityCommandValidator : AbstractValidator<ReviewOpportunityCommand>
{
    private static readonly string[] Decisions =
        ["qualify", "dismiss", "close", "reopen", "snooze", "assign", "verify", "merge"];

    public ReviewOpportunityCommandValidator(TimeProvider clock)
    {
        RuleFor(x => x.Input.Decision).Must(Decisions.Contains).WithMessage("Unknown review decision.");
        When(x => x.Input.Decision is "dismiss" or "verify", () => RuleFor(x => x.Input.Reason).Text(1, 1000, "Reason"))
            .Otherwise(() => RuleFor(x => x.Input.Reason).Text(0, 1000, "Reason"));
        RuleFor(x => x.Input.SnoozeUntil).Must(until => until > clock.GetUtcNow() && until <= clock.GetUtcNow().AddYears(1))
            .WithMessage("Choose a future date within one year.").When(x => x.Input.Decision == "snooze");
        RuleFor(x => x.Input.TargetId).Must((x, target) => target != x.Id)
            .WithMessage("Choose another opportunity.").When(x => x.Input.Decision == "merge");
        When(x => x.Input.Decision == "verify", () =>
        {
            RuleFor(x => x.Input.TimeZone).Must(zone => Rules.Clean(zone) is { Length: <= 128 } id &&
                    TimeZoneInfo.TryFindSystemTimeZoneById(id, out _))
                .WithMessage("Use a recognized time zone such as Europe/London.");
            RuleFor(x => x.Input.Url).Must(url => WebAddress.Parse(url) != null)
                .WithMessage("Supply the official link, a public HTTP or HTTPS address.");
        });
    }
}

public sealed class ReviewOpportunityCommandHandler(IXygnalDbContext db, OpportunityAccess access, Ingestion ingestion,
    Assignments assignments, TimeProvider clock)
    : IRequestHandler<ReviewOpportunityCommand, OpportunityView>
{
    public async Task<OpportunityView> Handle(ReviewOpportunityCommand request, CancellationToken ct)
    {
        var (actor, id, input) = request;
        Rules.Require(actor.IsMember && actor.Allows("triage"));
        var o = await access.FindAsync(actor, id, ct);
        Rules.Revision(o.Revision, input.Revision);
        var reason = Rules.Clean(input.Reason);
        switch (input.Decision)
        {
            case "qualify": o.Status = "qualified"; break;
            case "dismiss": o.Status = "dismissed"; break;
            case "close": o.Status = "closed"; break;
            case "reopen": o.Status = "new"; break;
            case "snooze":
                o.Status = "snoozed";
                o.SnoozeUntil = input.SnoozeUntil!.Value.ToUniversalTime();
                break;
            case "assign":
                await assignments.RequireMemberAsync(actor, input.OwnerId, ct);
                o.OwnerId = input.OwnerId;
                break;
            case "verify":
                Rules.Require(!actor.IsDelegated);
                o.VerifiedUrl = WebAddress.Link(input.Url);
                o.VerifiedDeadline = input.Deadline;
                o.TimeZone = TimeZoneInfo.FindSystemTimeZoneById(input.TimeZone!.Trim()).Id;
                reason = $"{reason} · {input.Deadline:yyyy-MM-dd} {o.TimeZone} · {o.VerifiedUrl}";
                await ingestion.RecalculateAsync(o, ct);
                break;
            case "merge":
                Rules.Require(!actor.IsDelegated);
                var target = await access.Visible(actor).SingleOrDefaultAsync(x => x.ProductId == o.ProductId
                    && x.Id == input.TargetId, ct) ?? throw new RuleException(404, "Choose a target in this product.");
                await MergeAsync(actor, o, target, ct);
                break;
        }
        if (o.Status != "snoozed") o.SnoozeUntil = null;
        o.Revision++;
        o.UpdatedAt = clock.GetUtcNow();
        ingestion.Record(o, actor.UserId, input.Decision, reason);
        await db.SaveChangesAsync(ct);
        if (input.Decision == "assign")
            await assignments.TellAsync(actor, o.OwnerId, o.AllowExport ? $"the match “{o.Title}”" : $"a match {TeamNews.Internal}", $"explore?id={o.Id}",
                $"match-{o.Id}-{o.Revision}", ct);
        return await access.ViewAsync(actor, o, ct);
    }

    private async Task MergeAsync(Actor actor, Opportunity source, Opportunity target, CancellationToken ct)
    {
        if (await db.WorkItems.AnyAsync(w => w.WorkspaceId == actor.WorkspaceId && w.OpportunityId == source.Id, ct))
            throw new RuleException(409, "Keep the opportunity with existing actions as the destination.");
        var signals = await db.Signals.Where(s => s.WorkspaceId == actor.WorkspaceId
            && (s.OpportunityId == source.Id || s.OpportunityId == target.Id)).ToListAsync(ct);
        foreach (var s in signals.Where(s => s.OpportunityId == source.Id))
        {
            s.OpportunityId = target.Id;
            s.Revision++;
        }
        var prior = await db.Reviews.Where(r => r.WorkspaceId == actor.WorkspaceId && r.OpportunityId == source.Id).ToListAsync(ct);
        foreach (var review in prior) review.OpportunityId = target.Id;
        foreach (var contact in await db.Contacts.Where(c => c.WorkspaceId == actor.WorkspaceId
            && c.OpportunityId == source.Id).ToListAsync(ct)) contact.OpportunityId = target.Id;
        source.Status = "merged";
        source.MergedInto = target.Id;
        Ingestion.Scrub(source);
        Ingestion.ResetVerification(target);
        await ingestion.RecalculateAsync(target, ct, signals);
        target.Revision++;
        target.UpdatedAt = clock.GetUtcNow();
        ingestion.Record(target, actor.UserId, "merge", "The evidence and review history were combined.");
    }
}
