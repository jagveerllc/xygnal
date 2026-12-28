using Jagveer.Platform.Runtime.Measurement;
using Xygnal.Application.Growth;

namespace Xygnal.Api.Endpoints;

public static class ContactEndpoints
{
    public static void MapContactEndpoints(this RouteGroupBuilder group, WebApplication app)
    {
        group.MapGet("/contacts", (Guid? productId, Guid? opportunityId, string? q, string? cursor, int? limit, ISender sender,
            Actor actor, CancellationToken ct) => sender.Send(new ListContactsQuery(actor, productId, opportunityId, q, cursor, limit), ct));
        group.MapPost("/contacts", (ContactRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new CreateContactCommand(actor, body), ct)).MeasureOnSuccess("contact_created");
        group.MapPost("/contacts/import", (ContactImport body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ImportContactsCommand(actor, body), ct));
        group.MapGet("/contacts/{id:guid}", (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new GetContactQuery(actor, id), ct));
        group.MapPut("/contacts/{id:guid}", (Guid id, ContactUpdate body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new UpdateContactCommand(actor, id, body), ct));
        group.MapPost("/contacts/{id:guid}/consent", (Guid id, ConsentRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ChangeConsentCommand(actor, id, body), ct));
        group.MapPost("/contacts/{id:guid}/touchpoints", (Guid id, NoteRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new AddContactNoteCommand(actor, id, body), ct));
        group.MapDelete("/contacts/{id:guid}", async (Guid id, int revision, ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new DeleteContactCommand(actor, id, revision), ct);
            return Results.NoContent();
        });

        // A GET can come from a mail scanner. Only POST changes consent.
        app.MapGet("/api/unsubscribe/{token}", () => Results.Content("""
            <!doctype html><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>Unsubscribe</title><h1>Unsubscribe from marketing emails</h1>
            <form method="post"><button name="List-Unsubscribe" value="One-Click">Unsubscribe</button></form>
            """, "text/html")).AllowAnonymous().Limit("unsubscribe", perMinute: 600);
        app.MapPost("/api/unsubscribe/{token}", async (string token, ISender sender, CancellationToken ct) =>
        {
            await sender.Send(new UnsubscribeCommand(token), ct);
            return Results.Text("Unsubscribe request received. You can close this page.");
        }).AllowAnonymous().Limit("unsubscribe", perMinute: 600);
    }
}
