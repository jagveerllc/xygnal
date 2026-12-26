namespace Xygnal.Application.Products;

public sealed record CreateProductCommand(Actor Actor, ProductInput Input) : IRequest<ProductView>;

public sealed class CreateProductCommandValidator : AbstractValidator<CreateProductCommand>
{
    public CreateProductCommandValidator() => RuleFor(x => x.Input).SetValidator(new ProductInputValidator());
}

public sealed class CreateProductCommandHandler(IXygnalDbContext db, TimeProvider clock) : IRequestHandler<CreateProductCommand, ProductView>
{
    public async Task<ProductView> Handle(CreateProductCommand request, CancellationToken ct)
    {
        var actor = request.Actor;
        ProductAccess.RequireEditor(actor);
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        actor.RequireRoom("products", await db.Products.In(actor).CountAsync(p => !p.IsSample, ct));
        var product = new Product { WorkspaceId = actor.WorkspaceId, CreatedAt = clock.GetUtcNow() };
        request.Input.Apply(product);
        db.Products.Add(product);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return ProductView.Of(product);
    }
}
