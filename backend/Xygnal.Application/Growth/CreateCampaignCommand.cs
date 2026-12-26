using Xygnal.Application.Products;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

public sealed record CreateCampaignCommand(Actor Actor, CampaignRequest Input) : IRequest<CampaignView>;

public sealed class CampaignRequestValidator : AbstractValidator<CampaignRequest>
{
    public CampaignRequestValidator()
    {
        RuleFor(x => x.Name).Text(1, 140, "Campaign name", singleLine: true);
        RuleFor(x => x.Goal).Text(1, 400, "Campaign goal");
    }
}

public sealed class CreateCampaignCommandValidator : AbstractValidator<CreateCampaignCommand>
{
    public CreateCampaignCommandValidator(CampaignRequestValidator input) => RuleFor(x => x.Input).SetValidator(input);
}

public sealed class CreateCampaignCommandHandler(IXygnalDbContext db) : IRequestHandler<CreateCampaignCommand, CampaignView>
{
    public async Task<CampaignView> Handle(CreateCampaignCommand request, CancellationToken ct)
    {
        var (actor, input) = request;
        GrowthRules.RequireMember(actor);
        var product = await db.Products.GetAsync(actor.WorkspaceId, input.ProductId, ct);
        var campaign = new Campaign
        {
            WorkspaceId = actor.WorkspaceId, ProductId = product.Id,
            Name = Rules.Clean(input.Name)!, Goal = Rules.Clean(input.Goal)!, LaunchOn = input.LaunchOn
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync(ct);
        return CampaignView.Of(campaign);
    }
}
