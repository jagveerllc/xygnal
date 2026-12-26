using Microsoft.AspNetCore.DataProtection;
using Xygnal.Application.Products;
using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

/// <summary>
/// Pauses, resumes or refreshes a source, or gives a feedback source a new secret (<c>rotate</c>). One whose secret is gone,
/// such as after the person who connected it deleted their account, gets a new one when it is resumed.
/// </summary>
public sealed record ChangeSourceCommand(Actor Actor, Guid Id, string Operation, int Revision) : IRequest<SourceView>;

/// <summary>Removes a source and what only it supports.</summary>
public sealed record DeleteSourceCommand(Actor Actor, Guid Id, int Revision) : IRequest;

public sealed class ChangeSourceCommandHandler(IXygnalDbContext db, IDataProtectionProvider protection, TimeProvider clock)
    : IRequestHandler<ChangeSourceCommand, SourceView>
{
    public async Task<SourceView> Handle(ChangeSourceCommand request, CancellationToken ct)
    {
        var (actor, id, operation, revision) = request;
        Rules.Require(actor.IsAdmin && !actor.IsDelegated);
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var source = await FindAsync(db, actor, id, revision, ct);
        var now = clock.GetUtcNow();
        if (source.ExpiresAt <= now) throw new RuleException(409, "This source has expired.");
        source.Lease = null;
        source.LeaseUntil = null;
        string? secret = null;
        switch (operation)
        {
            case "pause":
                SourceRules.Pause(source, "Paused by an administrator.");
                break;
            case "resume" when source.Status == "paused":
                if (source.Kind != "manual") await SourceRules.RequireSlotAsync(db, actor, ct);
                source.AuthorId = actor.UserId;
                source.Status = "ready";
                source.Message = null;
                if (source.Kind == "feedback" && SourceRules.Secret(protection, source) == null)
                    secret = SourceRules.NewSecret(protection, source);
                if (SourceRules.IsFetched(source.Kind))
                {
                    source.Status = "pending";
                    source.IntervalHours = SourceRules.Interval(actor, source.Kind);
                    var next = source.LastSuccessAt?.AddHours(source.IntervalHours);
                    if (source.Failures > 0 && source.NextRunAt > (next ?? now)) next = source.NextRunAt;
                    source.NextRunAt = next > now ? next : now;
                }
                break;
            case "rotate" when source.Kind == "feedback":
                source.AuthorId = actor.UserId;
                source.AuthorizedAt = now;
                secret = SourceRules.NewSecret(protection, source);
                break;
            case "refresh" when source.Status != "paused" && SourceRules.IsFetched(source.Kind):
                if (source.Kind != "directory" && source.LastSuccessAt?.AddHours(SourceRules.Interval(actor, source.Kind)) > now || source.Failures > 0 && source.NextRunAt > now)
                    throw new RuleException(429, "Wait until the next allowed refresh.");
                if (source.Status == "pending") throw new RuleException(409, "Refresh already requested.");
                source.Status = "pending";
                source.NextRunAt = now;
                break;
            default: throw new RuleException(400, "This source does not support that operation.");
        }
        source.Revision++;
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return SourceRules.View(source, actor, now, secret);
    }

    internal static async Task<Source> FindAsync(IXygnalDbContext db, Actor actor, Guid id, int revision, CancellationToken ct)
    {
        var source = await db.Sources.SingleOrDefaultAsync(s => s.WorkspaceId == actor.WorkspaceId && s.Id == id, ct)
            ?? throw new RuleException(404, "Source not found.");
        Rules.Revision(source.Revision, revision);
        return source;
    }
}

public sealed class DeleteSourceCommandHandler(IXygnalDbContext db, Ingestion ingestion) : IRequestHandler<DeleteSourceCommand>
{
    public async Task Handle(DeleteSourceCommand request, CancellationToken ct)
    {
        var (actor, id, revision) = request;
        Rules.Require(actor.IsAdmin && !actor.IsDelegated);
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var source = await ChangeSourceCommandHandler.FindAsync(db, actor, id, revision, ct);
        await ingestion.RemoveAsync(source, ct);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
    }
}
