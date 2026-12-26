using Microsoft.AspNetCore.DataProtection;
using Xygnal.Application.Products;

namespace Xygnal.Application.Discovery;

public sealed record ConnectSourceCommand(Actor Actor, SourceRequest Input) : IRequest<SourceView>;

public sealed class ConnectSourceCommandValidator : AbstractValidator<ConnectSourceCommand>
{
    public ConnectSourceCommandValidator()
    {
        RuleFor(x => x.Input.Kind).Must(kind => kind is "directory" or "feed" or "page" or "feedback")
            .WithMessage("Unknown source type.");
        RuleFor(x => x.Input.Authorized).Must((x, authorized) => authorized && x.Input.RetentionDays is >= 1 and <= 365)
            .WithMessage("Confirm you can retrieve and store this source for 1 to 365 days.")
            .When(x => x.Input.Kind != "directory");
        RuleFor(x => x.Input.Url).Must(url => WebAddress.Fetchable(url) != null)
            .WithMessage("Enter a public HTTPS address without a sign-in, a port or a # part.")
            .When(x => x.Input.Kind is "feed" or "page");
        RuleFor(x => x.Input.Name).Text(0, 100, "Name");
    }
}

public sealed class ConnectSourceCommandHandler(IXygnalDbContext db, Ingestion ingestion, IDataProtectionProvider protection, TimeProvider clock)
    : IRequestHandler<ConnectSourceCommand, SourceView>
{
    public async Task<SourceView> Handle(ConnectSourceCommand request, CancellationToken ct)
    {
        var (actor, input) = request;
        Rules.Require(actor.IsAdmin && !actor.IsDelegated);
        var kind = input.Kind;
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var product = await db.Products.GetAsync(actor.WorkspaceId, input.ProductId, ct);
        if (product.IsSample && kind != "directory") throw new RuleException(400, "Use a real product for live connections.");
        var now = clock.GetUtcNow();
        var source = SourceRules.New(actor, product, kind, now, Rules.Clean(input.Name),
            kind is "feed" or "page" ? WebAddress.Fetchable(input.Url)!.AbsoluteUri : null,
            kind == "directory" || input.AllowExport && kind != "feedback",
            kind == "directory" ? null : input.RetentionDays);
        if (await db.Sources.AnyAsync(s => s.WorkspaceId == actor.WorkspaceId && s.ProductId == product.Id && s.Key == source.Key, ct))
            throw new RuleException(409, "This product already has that source. Change its settings in the list of sources.");
        if (!product.IsSample) await SourceRules.RequireSlotAsync(db, actor, ct);
        db.Sources.Add(source);
        var secret = kind == "feedback" ? SourceRules.NewSecret(protection, source) : null;
        if (kind == "directory") await ingestion.ImportDirectoryAsync(product, source, ct);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return SourceRules.View(source, actor, now, secret);
    }
}
