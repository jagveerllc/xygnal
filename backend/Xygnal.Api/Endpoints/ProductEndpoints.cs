using Xygnal.Application.Products;

namespace Xygnal.Api.Endpoints;

public static class ProductEndpoints
{
    public static void MapProductEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/products", (string? cursor, int? limit, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListProductsQuery(actor, cursor, limit), ct)).AllowKeys("read");
        group.MapPost("/products", (ProductInput input, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new CreateProductCommand(actor, input), ct));
        group.MapPost("/products/draft", (ProfileRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new DraftProfileCommand(actor, body.Url, body.Model), ct)).LimitAi();
        group.MapPut("/products/{id:guid}", (Guid id, ProductInput input, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new UpdateProductCommand(actor, id, input), ct));
        group.MapDelete("/products/{id:guid}", async (Guid id, int revision, ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new DeleteProductCommand(actor, id, revision), ct);
            return Results.NoContent();
        });
        group.MapPost("/samples", (ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new AddSamplesCommand(actor), ct));
        group.MapDelete("/samples", async (ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new RemoveSamplesCommand(actor), ct);
            return Results.NoContent();
        });
    }
}

public sealed record ProfileRequest(string? Url, string? Model);
