using Xygnal.Application.Actions;

namespace Xygnal.Api.Endpoints;

public static class ActionEndpoints
{
    /// <summary>What asks a connected account, or sends through one.</summary>
    private const string Outside = "connected-accounts";
    private const int PerMinute = 60;

    public static void MapActionEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/actions", (Guid? productId, Guid? opportunityId, Guid? campaignId, string? status, bool? mine, string? cursor,
            int? limit, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListActionsQuery(actor, productId, opportunityId, campaignId, status, mine ?? false, cursor, limit), ct))
            .AllowKeys("read");
        group.MapPost("/actions", (ActionDraft body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new SaveActionCommand(actor, null, body), ct)).AllowKeys("drafts");
        group.MapPut("/actions/{id:guid}", (Guid id, ActionDraft body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new SaveActionCommand(actor, id, body), ct)).AllowKeys("drafts");
        group.MapGet("/actions/{id:guid}", (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new GetActionQuery(actor, id), ct)).AllowKeys("read");
        group.MapGet("/actions/{id:guid}/history", (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new GetActionHistoryQuery(actor, id), ct));
        group.MapGet("/actions/{id:guid}/image", async (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
            Results.Bytes(await sender.Send(new GetActionImageQuery(actor, id), ct), "image/jpeg"));
        group.MapGet("/actions/{id:guid}/replies", (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListRepliesQuery(actor, id), ct)).Limit(Outside, PerMinute);
        group.MapPost("/actions/{id:guid}/preview", (Guid id, ActionDecision body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new PreviewActionCommand(actor, id, body.Revision), ct)).Limit(Outside, PerMinute);
        group.MapPost("/actions/{id:guid}/approve", (Guid id, ActionDecision body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new DecideActionCommand(actor, id, "approve", body), ct)).Limit(Outside, PerMinute);
        group.MapPost("/actions/{id:guid}/{step}", (Guid id, string step, ActionDecision body, ISender sender, Actor actor,
            CancellationToken ct) =>
            sender.Send(new DecideActionCommand(actor, id, step, body), ct));
    }
}
