using Xygnal.Application.Discovery;

namespace Xygnal.Application.Products;

/// <summary>Adds the sample products, once, with opportunities from the bundled directory.</summary>
public sealed record AddSamplesCommand(Actor Actor) : IRequest<ProductView[]>;

public sealed record RemoveSamplesCommand(Actor Actor) : IRequest;

public sealed class AddSamplesCommandHandler(IXygnalDbContext db, Ingestion ingestion, TimeProvider clock)
    : IRequestHandler<AddSamplesCommand, ProductView[]>
{
    public async Task<ProductView[]> Handle(AddSamplesCommand request, CancellationToken ct)
    {
        var actor = request.Actor;
        ProductAccess.RequireAdmin(actor);
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var existing = await db.Products.In(actor).AsNoTracking().Where(p => p.IsSample).OrderBy(p => p.Name).ToListAsync(ct);
        if (existing.Count != 0) return existing.Select(ProductView.Of).ToArray();
        var samples = new Product[]
        {
            new()
            {
                Name = "Example Arcade", Url = "https://arcade.example.org", Audience = "Game creators, indie developers, game jams",
                Problem = "Publish a playable browser game, share a prototype and collect feedback", Goal = "Publish a first game"
            },
            new()
            {
                Name = "Example Lab", Url = "https://lab.example.org", Audience = "Teachers, researchers and Python developers",
                Problem = "Share live interactive simulations of agent behavior in workshops", Goal = "Run a first simulation"
            }
        };
        foreach (var product in samples)
        {
            product.IsSample = true;
            product.WorkspaceId = actor.WorkspaceId;
            product.CreatedAt = clock.GetUtcNow();
            db.Products.Add(product);
        }
        await db.SaveChangesAsync(ct);
        foreach (var product in samples)
        {
            var source = SourceRules.New(actor, product, "directory", clock.GetUtcNow());
            db.Sources.Add(source);
            await ingestion.ImportDirectoryAsync(product, source, ct);
        }
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return samples.Select(ProductView.Of).ToArray();
    }
}

public sealed class RemoveSamplesCommandHandler(IXygnalDbContext db) : IRequestHandler<RemoveSamplesCommand>
{
    public async Task Handle(RemoveSamplesCommand request, CancellationToken ct)
    {
        ProductAccess.RequireAdmin(request.Actor);
        db.Products.RemoveRange(await db.Products.In(request.Actor).Where(p => p.IsSample).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }
}
