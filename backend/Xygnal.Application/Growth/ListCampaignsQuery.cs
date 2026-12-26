using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

public sealed record ListCampaignsQuery(Actor Actor, Guid? ProductId = null, string? Cursor = null, int? Limit = null)
    : IRequest<ListPage<CampaignView>>;

public sealed class ListCampaignsQueryHandler(IXygnalDbContext db) : IRequestHandler<ListCampaignsQuery, ListPage<CampaignView>>
{
    private static readonly ListOrder<Campaign> ByName = ListOrder<Campaign>.By(c => c.Name).ThenBy(c => c.Id);

    public async Task<ListPage<CampaignView>> Handle(ListCampaignsQuery request, CancellationToken ct)
    {
        var (actor, productId, cursor, limit) = request;
        Rules.Require(actor.Allows("read"), "Read permission is required.");
        var campaigns = db.Campaigns.AsNoTracking()
            .Where(c => c.WorkspaceId == actor.WorkspaceId && (productId == null || c.ProductId == productId));
        return (await ByName.PageAsync(campaigns, cursor, limit, ct)).Select(CampaignView.Of);
    }
}
