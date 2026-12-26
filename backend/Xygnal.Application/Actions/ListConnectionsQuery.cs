using Xygnal.Domain.Actions;

namespace Xygnal.Application.Actions;

/// <summary>The connected accounts, and what each channel needs before one can be connected.</summary>
public sealed record ListConnectionsQuery(Actor Actor, string? Cursor = null, int? Limit = null) : IRequest<ConnectionList>;

public sealed class ListConnectionsQueryHandler(IXygnalDbContext db, ChannelService channels, TimeProvider clock)
    : IRequestHandler<ListConnectionsQuery, ConnectionList>
{
    private static readonly ListOrder<ChannelGrant> Longest = ListOrder<ChannelGrant>.ByDescending(g => g.ExpiresAt).ThenBy(g => g.Id);

    public async Task<ConnectionList> Handle(ListConnectionsQuery request, CancellationToken ct)
    {
        var (actor, cursor, limit) = request;
        Rules.Require(!actor.IsDelegated, "Sign in to view connections.");
        var grants = actor.IsAdmin ? await Longest.PageAsync(db.ChannelGrants.AsNoTracking()
            .Where(g => g.WorkspaceId == actor.WorkspaceId && g.RevokedAt == null), cursor, limit, ct) : new([], null);
        var ids = grants.Items.Select(g => g.Id).ToArray();
        var working = (await db.OutsideAccounts.AsNoTracking().Where(a => ids.Contains(a.OwnerId)).ToListAsync(ct))
            .Where(a => a.Works(clock.GetUtcNow())).Select(a => a.OwnerId).ToHashSet();
        return new(
            grants.Items.Select(g => (Grant: g, Active: channels.IsActive(g), Works: working.Contains(g.Id) && g.ExpiresAt > clock.GetUtcNow()))
                .Select(x => new ConnectionView(x.Grant.Id, x.Grant.ProductId, x.Grant.Channel, x.Grant.Author, x.Grant.ExpiresAt, x.Grant.IsTeam,
                    x.Grant.CanRead && x.Active && x.Works, x.Grant.CanPublish && x.Active && x.Works, !x.Works,
                    channels.WebhookUrl(x.Grant))).ToArray(),
            grants.NextCursor,
            Channel.All.Where(channel => channel != Channel.Manual).Select(channel => new ChannelView(channel,
                channels.SignIn(channel) != null, actor.IsAdmin && channels.Endpoint(channel) != null, Reason(actor, channel))).ToArray());
    }

    private string? Reason(Actor actor, string channel) =>
        channel == Channel.Reddit ? "Manual only pending Reddit approval. Review subreddit rules and required flair."
        : !actor.IsAdmin ? "Only administrators can manage connected accounts."
        : channels.Endpoint(channel) == null ? "The operator has not enabled this channel." : null;
}
