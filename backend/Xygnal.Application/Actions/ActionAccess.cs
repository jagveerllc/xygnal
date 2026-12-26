using Xygnal.Application.Members;
using Xygnal.Domain.Actions;

namespace Xygnal.Application.Actions;

/// <summary>Which actions a person or an assistant may see. Reports, links and outcomes use the same rule as the list.</summary>
public static class ActionAccess
{
    public static IQueryable<WorkItem> Visible(IXygnalDbContext db, Actor actor, DateTimeOffset now)
    {
        var query = db.WorkItems.Where(w => w.WorkspaceId == actor.WorkspaceId);
        if (!actor.IsAdmin || actor.IsDelegated)
            query = query.Where(w => w.ContactId == null && w.Channel != Channel.Resend);
        query = query.Where(w => w.OpportunityId == null ||
            db.Opportunities.Any(o => o.WorkspaceId == actor.WorkspaceId && o.ProductId == w.ProductId &&
                o.Id == w.OpportunityId && (o.ExpiresAt == null || o.ExpiresAt > now || o.Status == "withdrawn")));
        if (actor.IsDelegated)
            query = query.Where(w => w.ConnectionId == null && (w.OpportunityId == null ||
                db.Opportunities.Any(o => o.WorkspaceId == actor.WorkspaceId && o.ProductId == w.ProductId &&
                    o.Id == w.OpportunityId && o.AllowExport && o.Status != "withdrawn" &&
                    (o.ExpiresAt == null || o.ExpiresAt > now))));
        return query;
    }

    /// <summary>What isn't finished.</summary>
    public static IQueryable<WorkItem> Open(IXygnalDbContext db, Actor actor, DateTimeOffset now) => Visible(db, actor, now)
        .Where(w => !WorkItem.Done.Contains(w.Status) && !WorkItem.Stopped.Contains(w.Status));

    /// <summary>What the person still has to do: their own actions and those that no other member has.</summary>
    public static IQueryable<WorkItem> ToDo(IXygnalDbContext db, Actor actor, DateTimeOffset now)
    {
        var (others, admins) = (Assignments.Others(db, actor), Assignments.Others(db, actor, admins: true));
        return Open(db, actor, now).Where(w =>
            !admins.Any(id => id == w.OwnerId) && !(w.ContactId == null && others.Any(id => id == w.OwnerId)));
    }

    /// <summary>The matches that are for internal use only. An action often has the title of its match.</summary>
    public static IQueryable<Guid> InternalMatches(IXygnalDbContext db, Guid workspaceId) =>
        db.Opportunities.Where(o => o.WorkspaceId == workspaceId && !o.AllowExport).Select(o => o.Id);

    /// <summary>
    /// What an email, a calendar or the workspace's channel calls an action. Who it is for stays inside Xygnal, and so does
    /// what a source for internal use only said.
    /// </summary>
    /// <param name="isInternal">Its match is one of <see cref="InternalMatches"/>.</param>
    public static string TitleOutside(string title, Guid? contactId, string channel, bool isInternal) =>
        isInternal ? $"An action for a match {TeamNews.Internal}"
        : contactId != null || channel == Channel.Resend ? "An action for a contact" : title;

    public static async Task<WorkItem> GetAsync(IXygnalDbContext db, Actor actor, Guid id, DateTimeOffset now, CancellationToken ct) =>
        await Visible(db, actor, now).SingleOrDefaultAsync(w => w.Id == id, ct) ?? throw new RuleException(404, "Action not found.");

    /// <summary>Connected accounts, recipients and approvals: a signed-in administrator, never a key or an assistant.</summary>
    public static void RequireAdmin(Actor actor) =>
        Rules.Require(actor.IsAdmin && !actor.IsDelegated, "Sign in as an administrator.");
}
