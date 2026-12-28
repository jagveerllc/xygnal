using Jagveer.Platform.Contracts.Formats;
using Jagveer.Platform.Runtime.Measurement;
using Xygnal.Application.Growth;

namespace Xygnal.Api.Endpoints;

public static class CampaignEndpoints
{
    public static void MapCampaignEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/campaigns", (Guid? productId, string? cursor, int? limit, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListCampaignsQuery(actor, productId, cursor, limit), ct)).AllowKeys("read");
        group.MapPost("/campaigns", (CampaignRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new CreateCampaignCommand(actor, body), ct)).MeasureOnSuccess("campaign_created");
        group.MapPut("/campaigns/{id:guid}", (Guid id, CampaignRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new UpdateCampaignCommand(actor, id, body), ct));
        group.MapDelete("/campaigns/{id:guid}", async (Guid id, int revision, ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new DeleteCampaignCommand(actor, id, revision), ct);
            return Results.NoContent();
        });
        group.MapGet("/links", (Guid? productId, Guid? campaignId, string? cursor, int? limit, ISender sender, Actor actor,
            CancellationToken ct) => sender.Send(new ListCampaignLinksQuery(actor, productId, campaignId, cursor, limit), ct));
        group.MapPost("/links", (LinkRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new CreateCampaignLinkCommand(actor, body), ct));
        group.MapDelete("/links/{id:guid}", async (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new DisableCampaignLinkCommand(actor, id), ct);
            return Results.NoContent();
        });
        group.MapGet("/outcomes", (Guid? productId, Guid? campaignId, Guid? opportunityId, Guid? actionId, DateTimeOffset? from,
            string? cursor, int? limit, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListOutcomesQuery(actor, productId, campaignId, opportunityId, actionId, from, cursor, limit), ct));
        group.MapDelete("/outcomes/{id:guid}", async (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new RemoveOutcomeCommand(actor, id), ct);
            return Results.NoContent();
        });
        group.MapPost("/outcomes", (OutcomeRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new RecordOutcomeCommand(actor, body), ct)).AllowKeys("outcomes");
        group.MapGet("/analytics", (Guid? productId, Guid? campaignId, DateTimeOffset? from, DateTimeOffset? to,
            ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new GetAnalyticsQuery(actor, productId, campaignId, from, to), ct)).AllowKeys("read");
        group.MapGet("/report", (Guid? productId, DateTimeOffset? from, DateTimeOffset? to, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new GetReportQuery(actor, productId, from, to), ct));
        group.MapGet("/report/csv", async (Guid? productId, DateTimeOffset? from, DateTimeOffset? to, ISender sender, Actor actor,
            CancellationToken ct) =>
            Results.Text(ReportFile.Write(await sender.Send(new GetReportQuery(actor, productId, from, to), ct)), Csv.ContentType));
    }
}
