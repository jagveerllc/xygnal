using Jagveer.Platform.Runtime;
using Xygnal.Application.Research;

namespace Xygnal.Api.Endpoints;

/// <summary>Web research, for signed-in members only.</summary>
public static class ResearchEndpoints
{
    public static void MapResearchEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/research", (ISender sender, Actor actor, CancellationToken ct) => sender.Send(new GetResearchQuery(actor), ct)).RequireInstanceFeature("research").Limit("research-read", perMinute: 60, atOnce: 5);
        group.MapPost("/research", (AskResearchRequest body, ISender sender, Actor actor, CancellationToken ct) =>
            sender.Send(new AskResearchCommand(actor, body.ProductId, body.Query, body.Model), ct)).RequireInstanceFeature("research").LimitAi();
    }

    /// <summary>An answer of the AI model can take minutes: each person has a few of them running, whatever they ask for.</summary>
    internal static void LimitAi(this RouteHandlerBuilder endpoint) => endpoint.Limit("ai", perMinute: 20, atOnce: 3);
}

public sealed record AskResearchRequest(Guid ProductId, string? Query, string? Model);
