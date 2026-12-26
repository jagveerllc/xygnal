using Xygnal.Application.Discovery;

namespace Xygnal.Application.Products;

public sealed record UpdateProductCommand(Actor Actor, Guid Id, ProductInput Input) : IRequest<ProductView>;

public sealed class UpdateProductCommandValidator : AbstractValidator<UpdateProductCommand>
{
    public UpdateProductCommandValidator() => RuleFor(x => x.Input).SetValidator(new ProductInputValidator());
}

public sealed class UpdateProductCommandHandler(IXygnalDbContext db, Ingestion ingestion) : IRequestHandler<UpdateProductCommand, ProductView>
{
    public async Task<ProductView> Handle(UpdateProductCommand request, CancellationToken ct)
    {
        ProductAccess.RequireEditor(request.Actor);
        await using var tx = await db.BeginWorkspaceWriteAsync(request.Actor.WorkspaceId, ct);
        var product = await db.Products.GetAsync(request.Actor.WorkspaceId, request.Id, ct);
        if (product.IsSample) throw new RuleException(409, "Create your own product to customize this profile.");
        Rules.Revision(product.Revision, request.Input.Revision);
        var (profile, exclusions, wordsOnly) = (Profile(product), product.Exclusions, product.WordsOnly);
        request.Input.Apply(product);
        product.Revision++;
        product.MatchAfter = null;
        product.MatchProblem = null;
        // The AI model has to look again at what it judged by another profile, and at what the words decided.
        var changed = profile != Profile(product) || wordsOnly && !product.WordsOnly;
        if (changed || wordsOnly != product.WordsOnly || exclusions != product.Exclusions)
            await ingestion.RematchAsync(product, ct, changed: changed);
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return ProductView.Of(product);
    }

    private static (string, string, string, string) Profile(Product product) =>
        (product.Name, product.Audience, product.Problem, product.Rule);
}
