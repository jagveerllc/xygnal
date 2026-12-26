using Xygnal.Application.Actions;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

public sealed record CreateCampaignLinkCommand(Actor Actor, LinkRequest Input) : IRequest<CampaignLinkView>;

public sealed class CreateCampaignLinkCommandHandler(IXygnalDbContext db, TimeProvider clock)
    : IRequestHandler<CreateCampaignLinkCommand, CampaignLinkView>
{
    public async Task<CampaignLinkView> Handle(CreateCampaignLinkCommand request, CancellationToken ct)
    {
        var (actor, input) = request;
        GrowthRules.RequireMember(actor);
        await using var transaction = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var product = await (from p in db.Products
                             join c in db.Campaigns on p.Id equals c.ProductId
                             where c.WorkspaceId == actor.WorkspaceId && p.WorkspaceId == actor.WorkspaceId &&
                                   c.Id == input.CampaignId && !p.IsSample
                             select p).SingleOrDefaultAsync(ct)
            ?? throw new RuleException(400, "Choose a campaign for a real product.");
        var now = clock.GetUtcNow();
        if (input.ActionId != null && !await ActionAccess.Visible(db, actor, now).AnyAsync(w =>
            w.Id == input.ActionId && w.ProductId == product.Id && w.CampaignId == input.CampaignId &&
            w.ContactId == null && w.Channel != "resend", ct))
            throw new RuleException(400, "Choose a campaign action without an individual recipient.");
        // Never redirect through Xygnal. Attach only the opaque campaign code to the registered origin.
        var website = WebAddress.Fetchable(product.Url)
            ?? throw new RuleException(400, "Set an HTTPS website on this product without a query or fragment first.");
        var landing = website.GetLeftPart(UriPartial.Authority) + "/";
        var link = await db.CampaignLinks.FirstOrDefaultAsync(l => l.WorkspaceId == actor.WorkspaceId &&
            l.CampaignId == input.CampaignId && l.ActionId == input.ActionId && l.DisabledAt == null && l.LandingPage == landing, ct);
        if (link != null) return CampaignLinkView.Of(link);
        link = new CampaignLink
        {
            WorkspaceId = actor.WorkspaceId, ProductId = product.Id, CampaignId = input.CampaignId,
            ActionId = input.ActionId, LandingPage = landing, CreatedAt = now
        };
        db.CampaignLinks.Add(link);
        await db.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
        return CampaignLinkView.Of(link);
    }
}
