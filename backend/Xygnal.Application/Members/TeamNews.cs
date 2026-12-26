using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Channels;
using Microsoft.AspNetCore.Http;
using Xygnal.Application.Actions;

namespace Xygnal.Application.Members;

/// <summary>What Xygnal posts to a workspace's own channel: a chat in Slack or Teams, or somebody's own server.</summary>
public sealed class TeamNews(IXygnalDbContext db, IChannels channels, AppInstance app)
{
    public const string Match = "match.found", Deadline = "match.deadline", Review = "action.review", Source = "source.stopped";

    /// <summary>What a title becomes when its source is for internal use only.</summary>
    public const string Internal = "from a source for internal use";

    /// <summary>Posts it once the caller saves the change that it is about, if the channel wants to hear about that.</summary>
    /// <param name="page">The page of the workspace that shows it.</param>
    public async Task TellAsync(Guid productId, string news, string text, string page, string? detail, object item, CancellationToken ct)
    {
        var place = await (from p in db.Products
                           join w in db.Workspaces on p.WorkspaceId equals w.Id
                           where p.Id == productId && !p.IsSample
                           select new { p.WorkspaceId, Product = p.Name, Workspace = w.Name, w.Slug }).SingleOrDefaultAsync(ct);
        if (place == null) return;
        await channels.PostAsync(place.WorkspaceId, new(news, text)
        {
            Url = $"{app.PublicUrl}/w/{Uri.EscapeDataString(place.Slug)}/{page}", Place = $"{place.Product} · {place.Workspace}",
            Detail = detail, Item = item
        }, ct);
    }
}

/// <summary>The workspace's admins decide where its news goes. In a Personal workspace nobody waits for a review.</summary>
public sealed class TeamNewsAccess(Actor actor, IXygnalDbContext db) : IChannelAccess
{
    public async Task<ChannelOwner> RequireAsync(HttpContext http, CancellationToken ct)
    {
        ActionAccess.RequireAdmin(actor);
        var name = await db.Workspaces.Where(w => w.Id == actor.WorkspaceId).Select(w => w.Name).SingleAsync(ct);
        string[] news = [TeamNews.Match, TeamNews.Deadline, TeamNews.Source];
        return new(actor.WorkspaceId, name, actor.IsPersonal ? news : [.. news, TeamNews.Review]);
    }
}
