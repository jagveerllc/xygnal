using Xygnal.Application.Workspaces;

namespace Xygnal.Application.Actions;

/// <summary>Replies to a post that a connected Caxadia account published.</summary>
public sealed record ListRepliesQuery(Actor Actor, Guid ActionId) : IRequest<IReadOnlyList<ReplyView>>;

public sealed class ListRepliesQueryHandler(IXygnalDbContext db, ChannelService channels, IProviderApi provider, IAuthority authority)
    : IRequestHandler<ListRepliesQuery, IReadOnlyList<ReplyView>>
{
    public async Task<IReadOnlyList<ReplyView>> Handle(ListRepliesQuery request, CancellationToken ct)
    {
        var (actor, id) = request;
        ActionAccess.RequireAdmin(actor);
        var action = await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.WorkspaceId == actor.WorkspaceId &&
            w.Id == id && w.Channel == Channel.Caxadia && w.Status == "published", ct)
            ?? throw new RuleException(404, "Published post not found.");
        var grant = await db.ChannelGrants.AsNoTracking().SingleOrDefaultAsync(g => g.WorkspaceId == actor.WorkspaceId &&
            g.Id == action.ConnectionId && g.ProductId == action.ProductId && g.CanRead, ct)
            ?? throw new RuleException(404, "Reader unavailable.");
        var owner = await authority.ResolveAsync(grant.WorkspaceId, grant.CreatedBy, ct);
        if (owner is not { IsAdmin: true, IsDelegated: false } || owner.WorkspaceId != grant.WorkspaceId ||
            owner.UserId != grant.CreatedBy || owner.ExternalId != actor.ExternalId)
            throw new RuleException(403, "Reconnect this account with a current administrator.");
        var account = await channels.VerifyAccountAsync(grant, actor.ExternalId, false, ct);
        return await provider.RepliesAsync(grant, await channels.TokenAsync(grant, ct), action, account.WorkspaceId, ct);
    }
}
