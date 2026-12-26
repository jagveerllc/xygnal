using Jagveer.Platform.Runtime.Channels;
using Xygnal.Application.Calendar;
using Xygnal.Application.Members;
using Xygnal.Application.Workspaces;

namespace Xygnal.Api.Endpoints;

/// <summary>The people of a workspace, and what is each person's own there.</summary>
public static class MemberEndpoints
{
    public static void MapMemberEndpoints(this RouteGroupBuilder group, WebApplication app)
    {
        group.MapGet("/members", (ISender sender, Actor actor, CancellationToken ct) => sender.Send(new ListMembersQuery(actor), ct));

        group.MapGet("/calendar", (ISender sender, Actor actor, CancellationToken ct) => sender.Send(new GetCalendarLinkQuery(actor), ct));
        group.MapPost("/calendar", (ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new CreateCalendarLinkCommand(actor), ct)).LimitSensitive();
        group.MapDelete("/calendar", async (ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new DeleteCalendarLinkCommand(actor), ct);
            return Results.NoContent();
        });

        group.MapChannel<TeamNewsAccess>("/channel");

        group.MapGet("/export", async (ISender sender, Actor actor, TimeProvider clock, CancellationToken ct) =>
            Results.Stream(await sender.Send(new ExportWorkspaceQuery(actor), ct), "application/zip",
                $"{actor.Slug}-{clock.GetUtcNow():yyyy-MM-dd}.zip")).Limit("exports", perMinute: 5, atOnce: 1);

        // Calendars can't sign in. The address itself is the secret. Many people's come from the same servers.
        app.MapGet("/api/calendar/{secret}.ics", async (string secret, ISender sender, CancellationToken ct) =>
            Results.Text(await sender.Send(new ReadCalendarQuery(secret), ct), "text/calendar")).AllowAnonymous().Limit("calendar", perMinute: 600);
    }
}
