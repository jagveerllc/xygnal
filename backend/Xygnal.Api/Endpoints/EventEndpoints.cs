using Xygnal.Application.Growth;

namespace Xygnal.Api.Endpoints;

public static class EventEndpoints
{
    public static void MapEventEndpoints(this RouteGroupBuilder group, WebApplication app)
    {
        group.MapGet("/event-keys", (ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListEventKeysQuery(actor), ct));
        group.MapPost("/event-key", (KeyRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new IssueEventKeyCommand(actor, body), ct));
        group.MapDelete("/event-key/{id:guid}", async (Guid id, int revision, ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new RevokeEventKeyCommand(actor, id, revision), ct);
            return Results.NoContent();
        });
        app.MapPost("/api/v1/events", async (HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            if (!Guid.TryParse(request.Headers["X-Xygnal-Key"].ToString(), out var key))
                throw new RuleException(401, "Invalid event key.");
            return await sender.Send(new ReceiveMilestoneCommand(key, request.Headers["X-Xygnal-Timestamp"].ToString(),
                request.Headers["X-Xygnal-Signature"].ToString(), await request.ReadSignedJsonAsync(4096, ct)), ct);
        }).AllowAnonymous().Limit("events", perMinute: 600);
    }
}
