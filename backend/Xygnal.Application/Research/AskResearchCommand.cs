using Microsoft.Extensions.Options;
using Xygnal.Application.Ai;

namespace Xygnal.Application.Research;

/// <summary>Asks one question about a product. The answer goes back to the person and is not stored.</summary>
public sealed record AskResearchCommand(Actor Actor, Guid ProductId, string? Query, string? Model) : IRequest<GroundedAnswer>;

public sealed class AskResearchCommandValidator : AbstractValidator<AskResearchCommand>
{
    public AskResearchCommandValidator() => RuleFor(x => x.Query)
        .Must(query => !string.IsNullOrWhiteSpace(query) && query.Length <= AiLimits.QuestionLength)
        .WithMessage($"Enter a public research question of up to {AiLimits.QuestionLength} characters.");
}

public sealed class AskResearchCommandHandler(IXygnalDbContext db, AiRequests requests, Purchases purchases, IWebResearch web, AiModels models,
    IOptions<AiLimits> limits) : IRequestHandler<AskResearchCommand, GroundedAnswer>
{
    /// <summary>What a deployment can sell on its own: <c>Commerce:Resources:Research</c>.</summary>
    public const string Part = "research";

    /// <summary>Whether a setting names it. Settings may be written with capitals.</summary>
    public static bool IsPart(string name) => name.Equals(Part, StringComparison.OrdinalIgnoreCase);

    public async Task<GroundedAnswer> Handle(AskResearchCommand request, CancellationToken ct)
    {
        if (!web.IsAvailable) throw new FeatureDisabledException(Part);
        var actor = request.Actor;
        await requests.RemainingAsync(actor, ct);
        var model = models.Choose(request.Model);
        if (!await db.Products.AnyAsync(p => p.WorkspaceId == actor.WorkspaceId && p.Id == request.ProductId && !p.IsSample, ct))
            throw new RuleException(404, "Choose a real product for web research.");
        await purchases.RequireAsync(Part, actor.Subject, ct);
        return await requests.AskAsync(actor, model, limits.Value.ReserveQuestion(model), limits.Value.QueriesPerRequest,
            asking => web.QueryAsync(request.Query!, model, asking), ct);
    }
}
