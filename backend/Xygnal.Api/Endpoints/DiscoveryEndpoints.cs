using Jagveer.Platform.Runtime.Measurement;
using Xygnal.Application.Actions;
using Xygnal.Application.Discovery;

namespace Xygnal.Api.Endpoints;

public static class DiscoveryEndpoints
{
    public static void MapDiscoveryEndpoints(this RouteGroupBuilder group, WebApplication app)
    {
        group.MapGet("/sources", (string? cursor, int? limit, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListSourcesQuery(actor, cursor, limit), ct)).AllowKeys("read");
        group.MapGet("/sources/suggestions", (Guid productId, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListSuggestionsQuery(actor, productId), ct));
        group.MapPost("/sources", (SourceRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ConnectSourceCommand(actor, body), ct));
        group.MapPost("/sources/{id:guid}/{operation:regex(^(pause|resume|refresh|rotate)$)}", (Guid id, string operation,
            ExpectedVersion version, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ChangeSourceCommand(actor, id, operation, version.Revision), ct));
        group.MapPut("/sources/{id:guid}", (Guid id, SourceChange body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new UpdateSourceCommand(actor, id, body), ct));
        group.MapDelete("/sources/{id:guid}", async (Guid id, int revision, ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new DeleteSourceCommand(actor, id, revision), ct);
            return Results.NoContent();
        });
        group.MapPost("/imports", (ImportRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ImportObservationsCommand(actor, body), ct)).AllowKeys("triage");
        group.MapGet("/opportunities", (Guid? productId, string? q, string? status, string? kind, string? cursor, int? limit,
            ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListOpportunitiesQuery(actor, productId, q, status, kind, cursor, limit), ct))
            .AllowKeys("read");
        group.MapGet("/workload", (ISender sender, Actor actor, CancellationToken ct) => sender.Send(new ListWorkloadQuery(actor), ct));
        group.MapGet("/opportunities/{id:guid}", (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new GetOpportunityQuery(actor, id), ct)).AllowKeys("read");
        group.MapPost("/opportunities/{id:guid}/review", (Guid id, Review body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ReviewOpportunityCommand(actor, id, body), ct)).MeasureOnSuccess("opportunity_updated").AllowKeys("triage");
        group.MapPost("/opportunities/{id:guid}/draft", (Guid id, DraftRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new DraftMessageCommand(actor, id, body.Note, body.Model), ct)).LimitAi();
        group.MapGet("/signals", (Guid? productId, string? q, string? status, string? kind, string? cursor, int? limit,
            ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListSignalsQuery(actor, productId, q, status, kind, cursor, limit), ct))
            .AllowKeys("read");
        group.MapGet("/signals/{id:guid}/revisions", (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListSignalRevisionsQuery(actor, id), ct));
        group.MapGet("/views", (string? cursor, int? limit, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListViewsQuery(actor, cursor, limit), ct));
        group.MapPost("/views", (SaveView body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new SaveViewCommand(actor, body), ct));
        group.MapDelete("/views/{id:guid}", async (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new DeleteViewCommand(actor, id), ct);
            return Results.NoContent();
        });
        app.MapPost("/api/feedback/{workspaceId:guid}/{id:guid}", Feedback)
            .Limit("events", perMinute: 600).AllowAnonymous();
    }

    private static async Task<IResult> Feedback(Guid workspaceId, Guid id, HttpRequest request, ISender sender,
        CancellationToken ct)
    {
        if (!long.TryParse(request.Headers["X-Xygnal-Timestamp"], out var timestamp) ||
            request.Headers["X-Xygnal-Signature"].ToString() is not { Length: 64 } signature)
            throw new RuleException(401, "Invalid feedback signature.");
        await sender.Send(new ReceiveFeedbackCommand(workspaceId, id, timestamp, signature, await request.ReadSignedJsonAsync(16 * 1024, ct)), ct);
        return Results.NoContent();
    }
}

public sealed record DraftRequest(string? Note, string? Model);
