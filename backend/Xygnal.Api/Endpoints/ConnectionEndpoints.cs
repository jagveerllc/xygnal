using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.OutsideAccounts;
using Xygnal.Application.Actions;

namespace Xygnal.Api.Endpoints;

public static class ConnectionEndpoints
{
    public static void MapConnectionEndpoints(this RouteGroupBuilder group, WebApplication app)
    {
        group.MapGet("/connections", (string? cursor, int? limit, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ListConnectionsQuery(actor, cursor, limit), ct));
        group.MapPost("/connections", (GrantInput body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new ConnectAccountCommand(actor, body), ct)).LimitSensitive();
        group.MapDelete("/connections/{id:guid}", async (Guid id, ISender sender, Actor actor, CancellationToken ct) =>
        {
            await sender.Send(new DisconnectAccountCommand(actor, id), ct);
            return Results.NoContent();
        });
        group.MapPost("/connections/oauth", async (StartLogin body, HttpContext context, ISender sender, Actor actor, OutsideSignIn signIn,
            AppInstance site, CancellationToken ct) =>
        {
            var provider = await sender.Send(new StartProviderLoginCommand(actor, body), ct);
            var callback = ProviderLogin.Callback(site, provider.Id);
            var ticket = signIn.Start(context, provider.Id, callback, new ProviderLogin(actor.WorkspaceId, actor.UserId, body));
            return new { AuthorizationUrl = provider.SignInUrl(callback, ticket) };
        }).LimitSensitive();

        // The providers' side: their sign-in returns here, they fetch images here and report deliveries here.
        var providers = app.MapGroup("/api/delivery").AllowAnonymous();
        providers.MapGet("/oauth/{channel}", async (string channel, HttpContext context, ISender sender, OutsideSignIn signIn,
            AppInstance site, CancellationToken ct) =>
        {
            var back = signIn.Return<ProviderLogin>(context, channel, ProviderLogin.Callback(site, channel)) ?? throw new RuleException(400,
                "Connection request expired or belongs to a different browser. Start again from Connections.");
            return Results.LocalRedirect(await sender.Send(new CompleteProviderLoginCommand(back), ct));
        }).LimitSensitive();
        providers.MapGet("/media/{token}.jpg", async (string token, ISender sender, CancellationToken ct) =>
            Results.Bytes(await sender.Send(new GetDeliveryImageQuery(token), ct), "image/jpeg")).LimitSensitive();
        providers.MapPost("/resend/{connectionId:guid}", async (Guid connectionId, HttpRequest request, ISender sender,
            CancellationToken ct) =>
        {
            await sender.Send(new ReceiveResendEventCommand(connectionId, request.Headers["svix-id"].ToString(),
                request.Headers["svix-timestamp"].ToString(), request.Headers["svix-signature"].ToString(),
                await request.ReadSignedJsonAsync(128 * 1024, ct)), ct);
            return Results.NoContent();
        }).Limit("events", perMinute: 600);
    }
}
