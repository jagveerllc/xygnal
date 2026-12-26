using Xygnal.Application.Products;

namespace Xygnal.Application.Discovery;

/// <summary>The directory's feeds that fit a product best and that it doesn't read yet.</summary>
public sealed record ListSuggestionsQuery(Actor Actor, Guid ProductId) : IRequest<IReadOnlyList<Venue>>;

public sealed class ListSuggestionsQueryHandler(IXygnalDbContext db) : IRequestHandler<ListSuggestionsQuery, IReadOnlyList<Venue>>
{
    private const int Most = 6;

    public async Task<IReadOnlyList<Venue>> Handle(ListSuggestionsQuery request, CancellationToken ct)
    {
        var (actor, productId) = request;
        Rules.Require(actor.IsAdmin && !actor.IsDelegated);
        var product = await db.Products.GetAsync(actor.WorkspaceId, productId, ct);
        var connected = await db.Sources.Where(s => s.WorkspaceId == actor.WorkspaceId && s.ProductId == productId && s.Kind == "feed")
            .Select(s => s.Url).ToListAsync(ct);
        // What the AI model made of them, when the product has the directory. The others are compared by their words.
        var fits = await db.Opportunities.Where(o => o.WorkspaceId == actor.WorkspaceId && o.ProductId == productId && o.Kind != null && o.Fit != null)
            .ToDictionaryAsync(o => o.Key, o => o.Fit!.Value, ct);
        return [.. StarterDirectory.Venues.Where(v => v.Feed != null && !connected.Contains(v.Feed))
            .Select(v => (Venue: v, Strength: fits.TryGetValue(ObservationReader.GroupKey(v.Row), out var fit) ? 3 * fit
                : Ranking.Strength(product, $"{v.Title} {v.Text}")))
            .Where(x => x.Strength > 1).OrderByDescending(x => x.Strength).ThenBy(x => x.Venue.Title).Take(Most).Select(x => x.Venue)];
    }
}
