using Xygnal.Application.Ai;

namespace Xygnal.Application.Research;

/// <summary>Whether the workspace can ask a question now.</summary>
public sealed record GetResearchQuery(Actor Actor) : IRequest<ResearchAvailability>;

public sealed class GetResearchQueryHandler(AiRequests requests, IWebResearch web, Purchases purchases)
    : IRequestHandler<GetResearchQuery, ResearchAvailability>
{
    public async Task<ResearchAvailability> Handle(GetResearchQuery request, CancellationToken ct)
    {
        try
        {
            if (!web.IsAvailable) throw new FeatureDisabledException(AskResearchCommandHandler.Part);
            var remaining = await requests.RemainingAsync(request.Actor, ct);
            await purchases.RequireAsync(AskResearchCommandHandler.Part, request.Actor.Subject, ct);
            return new(true, null, remaining, AiLimits.QuestionLength, false, null);
        }
        catch (ProblemException e)
        {
            return new(false, e.Message, 0, AiLimits.QuestionLength, e is FeatureNotIncludedException,
                e is PurchaseRequiredException ? e.Links[AccountPages.Upgrade] : null);
        }
    }
}
