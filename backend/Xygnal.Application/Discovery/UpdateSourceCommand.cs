using Xygnal.Application.Products;

namespace Xygnal.Application.Discovery;

/// <summary>Changes a source's name, who may read it and how long it is kept. Null leaves the retention as it is.</summary>
public sealed record UpdateSourceCommand(Actor Actor, Guid Id, SourceChange Input) : IRequest<SourceView>;

public sealed class UpdateSourceCommandValidator : AbstractValidator<UpdateSourceCommand>
{
    public UpdateSourceCommandValidator()
    {
        RuleFor(x => x.Input.Name).Text(1, 100, "Name");
        RuleFor(x => x.Input.RetentionDays).InclusiveBetween(1, 365).WithMessage("Keep a source for 1 to 365 days.");
    }
}

public sealed class UpdateSourceCommandHandler(IXygnalDbContext db, Ingestion ingestion, TimeProvider clock)
    : IRequestHandler<UpdateSourceCommand, SourceView>
{
    public async Task<SourceView> Handle(UpdateSourceCommand request, CancellationToken ct)
    {
        var (actor, id, input) = request;
        Rules.Require(actor.IsAdmin && !actor.IsDelegated);
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var source = await ChangeSourceCommandHandler.FindAsync(db, actor, id, input.Revision, ct);
        var now = clock.GetUtcNow();
        if (source.ExpiresAt <= now) throw new RuleException(409, "This source has expired.");
        if (input.AllowExport && source.Kind == "feedback")
            throw new RuleException(400, "Assistants and API keys can't read product feedback.");
        var before = (source.AllowExport, source.ExpiresAt);
        source.Name = Rules.Clean(input.Name)!;
        source.AllowExport = input.AllowExport;
        // The directory and what members add have no end date.
        if (source.ExpiresAt != null && input.RetentionDays is { } days) source.ExpiresAt = now.AddDays(days);
        source.Revision++;
        if (before != (source.AllowExport, source.ExpiresAt))
            await ingestion.RematchAsync(await db.Products.GetAsync(actor.WorkspaceId, source.ProductId, ct), ct, source.Id);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return SourceRules.View(source, actor, now);
    }
}
