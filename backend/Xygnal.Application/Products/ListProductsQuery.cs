namespace Xygnal.Application.Products;

/// <summary>The products by name, samples last.</summary>
public sealed record ListProductsQuery(Actor Actor, string? Cursor = null, int? Limit = null) : IRequest<ListPage<ProductView>>;

public sealed class ListProductsQueryHandler(IXygnalDbContext db) : IRequestHandler<ListProductsQuery, ListPage<ProductView>>
{
    private static readonly ListOrder<Product> ByName = ListOrder<Product>.By(p => p.IsSample ? 1 : 0).ThenBy(p => p.Name).ThenBy(p => p.Id);

    public async Task<ListPage<ProductView>> Handle(ListProductsQuery request, CancellationToken ct)
    {
        var (actor, cursor, limit) = request;
        Rules.Require(actor.Allows("read"));
        return (await ByName.PageAsync(db.Products.In(actor).AsNoTracking(), cursor, limit, ct)).Select(ProductView.Of);
    }
}
