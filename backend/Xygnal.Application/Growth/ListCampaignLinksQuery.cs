using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>The links that work, newest first.</summary>
public sealed record ListCampaignLinksQuery(Actor Actor, Guid? ProductId = null, Guid? CampaignId = null, string? Cursor = null,
    int? Limit = null) : IRequest<ListPage<CampaignLinkView>>;

public sealed class ListCampaignLinksQueryHandler(IXygnalDbContext db)
    : IRequestHandler<ListCampaignLinksQuery, ListPage<CampaignLinkView>>
{
    private static readonly ListOrder<CampaignLink> Newest = ListOrder<CampaignLink>.ByDescending(l => l.CreatedAt).ThenBy(l => l.Id);

    public async Task<ListPage<CampaignLinkView>> Handle(ListCampaignLinksQuery request, CancellationToken ct)
    {
        var (actor, productId, campaignId, cursor, limit) = request;
        GrowthRules.RequireMember(actor);
        var links = db.CampaignLinks.AsNoTracking().Where(l => l.WorkspaceId == actor.WorkspaceId && l.DisabledAt == null
            && (productId == null || l.ProductId == productId) && (campaignId == null || l.CampaignId == campaignId));
        return (await Newest.PageAsync(links, cursor, limit, ct)).Select(CampaignLinkView.Of);
    }
}
