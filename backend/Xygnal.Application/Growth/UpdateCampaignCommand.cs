namespace Xygnal.Application.Growth;

/// <summary>Changes a campaign. The due dates of its open manual actions move along with the day of the launch.</summary>
public sealed record UpdateCampaignCommand(Actor Actor, Guid Id, CampaignRequest Input) : IRequest<CampaignView>;

public sealed class UpdateCampaignCommandValidator : AbstractValidator<UpdateCampaignCommand>
{
    public UpdateCampaignCommandValidator(CampaignRequestValidator input) => RuleFor(x => x.Input).SetValidator(input);
}

public sealed class UpdateCampaignCommandHandler(IXygnalDbContext db, TimeProvider clock) : IRequestHandler<UpdateCampaignCommand, CampaignView>
{
    public async Task<CampaignView> Handle(UpdateCampaignCommand request, CancellationToken ct)
    {
        var (actor, id, input) = request;
        GrowthRules.RequireMember(actor);
        var campaign = await db.Campaigns.SingleOrDefaultAsync(c => c.WorkspaceId == actor.WorkspaceId &&
            c.ProductId == input.ProductId && c.Id == id, ct) ?? throw new RuleException(404, "Campaign not found.");
        Rules.Revision(campaign.Revision, input.Revision);
        campaign.Revision++;
        campaign.Name = Rules.Clean(input.Name)!;
        campaign.Goal = Rules.Clean(input.Goal)!;
        if (campaign.LaunchOn is { } from && input.LaunchOn is { } to && from != to)
        {
            var actions = await db.WorkItems.Where(w => w.WorkspaceId == actor.WorkspaceId && w.CampaignId == id && w.DueAt != null
                && w.ConnectionId == null && (w.Status == "draft" || w.Status == "review" || w.Status == "ready")).ToListAsync(ct);
            foreach (var action in actions)
            {
                action.DueAt = action.DueAt!.Value.AddDays(to.DayNumber - from.DayNumber);
                db.WorkChanges.Add(action.Change(actor.UserId, clock.GetUtcNow(), action.Status, action.Problem));
            }
        }
        campaign.LaunchOn = input.LaunchOn;
        await db.SaveChangesAsync(ct);
        return CampaignView.Of(campaign);
    }
}
