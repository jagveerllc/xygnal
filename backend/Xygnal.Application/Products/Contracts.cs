namespace Xygnal.Application.Products;

public sealed record ProductInput(string Name, string Audience, string Problem, string Goal,
    string? Url = null, string? Exclusions = null, int? Revision = null, bool WordsOnly = false,
    string? Rule = null, string? Kit = null)
{
    /// <summary>Writes the validated profile to <paramref name="product"/>.</summary>
    internal void Apply(Product product)
    {
        product.Name = Rules.Clean(Name)!;
        product.Audience = Rules.Clean(Audience)!;
        product.Problem = Rules.Clean(Problem)!;
        product.Goal = Rules.Clean(Goal)!;
        product.Url = Rules.Clean(Url) ?? "";
        product.Exclusions = Rules.Clean(Exclusions) ?? "";
        product.WordsOnly = WordsOnly;
        product.Rule = Rules.Clean(Rule) ?? "";
        product.Kit = Rules.Clean(Kit) ?? "";
    }
}

/// <param name="Rule">What a good match is in the maker's words. Only the AI model reads it.</param>
/// <param name="Kit">Who the maker is and what they have to show. AI drafts use it.</param>
/// <param name="WordsOnly">Its posts are matched by words only, without the AI model.</param>
/// <param name="MatchProblem">The problem code that keeps the AI model from matching now. Null when nothing does.</param>
public sealed record ProductView(Guid Id, Guid WorkspaceId, string Name, string Url, string Audience, string Problem,
    string Exclusions, string Goal, bool IsSample, int Revision, DateTimeOffset CreatedAt, bool WordsOnly, string? MatchProblem,
    string Rule, string Kit)
{
    public static ProductView Of(Product p) => new(p.Id, p.WorkspaceId, p.Name, p.Url, p.Audience, p.Problem,
        p.Exclusions, p.Goal, p.IsSample, p.Revision, p.CreatedAt, p.WordsOnly, p.MatchProblem, p.Rule, p.Kit);
}

public sealed class ProductInputValidator : AbstractValidator<ProductInput>
{
    public ProductInputValidator()
    {
        RuleFor(x => x.Name).Text(1, 100, "Product name");
        RuleFor(x => x.Audience).Text(1, 500, "Audience");
        RuleFor(x => x.Problem).Text(1, 1000, "Problem");
        RuleFor(x => x.Goal).Text(1, 300, "Goal");
        RuleFor(x => x.Exclusions).Text(0, 500, "Exclusions");
        RuleFor(x => x.Rule).Text(0, 500, "What a good match is");
        RuleFor(x => x.Kit).Text(0, 2000, "Facts for drafts");
        RuleFor(x => x.Url).Text(0, 1024, "Website")
            .Must(url => string.IsNullOrWhiteSpace(url) || WebAddress.Parse(url, https: true) != null)
            .WithMessage("Enter a public HTTPS website without credentials or a port, or leave it blank.");
    }
}

/// <summary>The queries and checks that product requests share.</summary>
internal static class ProductAccess
{
    public static IQueryable<Product> In(this DbSet<Product> products, Actor actor) =>
        products.Where(p => p.WorkspaceId == actor.WorkspaceId);

    public static async Task<Product> GetAsync(this DbSet<Product> products, Guid workspaceId, Guid id, CancellationToken ct) =>
        await products.SingleOrDefaultAsync(p => p.WorkspaceId == workspaceId && p.Id == id, ct)
        ?? throw new RuleException(404, "Product not found.");

    public static void RequireEditor(Actor actor) =>
        Rules.Require(actor.IsMember && !actor.IsDelegated, "You cannot manage these products.");

    public static void RequireAdmin(Actor actor) =>
        Rules.Require(actor.IsAdmin && !actor.IsDelegated, "You cannot manage these products.");
}
