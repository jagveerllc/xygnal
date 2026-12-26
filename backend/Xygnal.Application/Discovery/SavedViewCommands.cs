using Xygnal.Application.Products;
using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

public sealed record ListViewsQuery(Actor Actor, string? Cursor = null, int? Limit = null) : IRequest<ListPage<SavedViewView>>;
public sealed record SaveViewCommand(Actor Actor, SaveView Input) : IRequest<SavedViewView>;
public sealed record DeleteViewCommand(Actor Actor, Guid Id) : IRequest;

public sealed class ListViewsQueryHandler(IXygnalDbContext db) : IRequestHandler<ListViewsQuery, ListPage<SavedViewView>>
{
    private static readonly ListOrder<SavedView> ByName = ListOrder<SavedView>.By(v => v.Name).ThenBy(v => v.Id);

    public async Task<ListPage<SavedViewView>> Handle(ListViewsQuery request, CancellationToken ct)
    {
        var (actor, cursor, limit) = request;
        Rules.Require(!actor.IsDelegated);
        var views = db.Views.AsNoTracking().Where(v => v.WorkspaceId == actor.WorkspaceId && (v.UserId == actor.UserId || v.Shared));
        return (await ByName.PageAsync(views, cursor, limit, ct)).Select(v => SavedViewView.Of(v, actor));
    }
}

public sealed class SaveViewCommandValidator : AbstractValidator<SaveViewCommand>
{
    public SaveViewCommandValidator()
    {
        RuleFor(x => x.Input.Name).Text(1, 100, "Name");
        RuleFor(x => x.Input.Q).SearchText();
        RuleFor(x => x.Input.Status).OpportunityStatus();
        RuleFor(x => x.Input.Kind).OpportunityKind();
        RuleFor(x => x.Input.Tab).Must(tab => tab is "opportunities" or "signals").WithMessage("Unknown list.");
    }
}

public sealed class SaveViewCommandHandler(IXygnalDbContext db) : IRequestHandler<SaveViewCommand, SavedViewView>
{
    public async Task<SavedViewView> Handle(SaveViewCommand request, CancellationToken ct)
    {
        var (actor, input) = request;
        Rules.Require(!actor.IsDelegated && (!input.Shared || actor.IsMember));
        if (input.ProductId is { } productId) await db.Products.GetAsync(actor.WorkspaceId, productId, ct);
        var view = new SavedView
        {
            WorkspaceId = actor.WorkspaceId, ProductId = input.ProductId, UserId = actor.UserId,
            Name = Rules.Clean(input.Name)!, Q = Rules.Clean(input.Q), Status = input.Status, Shared = input.Shared,
            Tab = input.Tab, Kind = input.Kind
        };
        db.Views.Add(view);
        await db.SaveChangesAsync(ct);
        return SavedViewView.Of(view, actor);
    }
}

public sealed class DeleteViewCommandHandler(IXygnalDbContext db) : IRequestHandler<DeleteViewCommand>
{
    public async Task Handle(DeleteViewCommand request, CancellationToken ct)
    {
        var (actor, id) = request;
        Rules.Require(!actor.IsDelegated);
        var view = await db.Views.SingleOrDefaultAsync(v => v.WorkspaceId == actor.WorkspaceId && v.Id == id
            && (v.UserId == actor.UserId || v.Shared && actor.IsAdmin), ct) ?? throw new RuleException(404, "View not found.");
        db.Views.Remove(view);
        await db.SaveChangesAsync(ct);
    }
}
