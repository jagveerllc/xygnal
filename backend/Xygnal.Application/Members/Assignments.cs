using Jagveer.Platform.Accounts.Client;
using Jagveer.Platform.Contracts.Accounts;
using Jagveer.Platform.Runtime.Accounts;
using Microsoft.Extensions.Logging;

namespace Xygnal.Application.Members;

/// <summary>Gives a match, an action or a contact to a member, and tells them by email.</summary>
public sealed class Assignments(IXygnalDbContext db, EmailClient email, AppInstance app, ILogger<Assignments> logger)
{
    /// <summary>Refuses someone who can't take it on. Null is nobody.</summary>
    /// <param name="admin">Only admins may see it.</param>
    public async Task RequireMemberAsync(Actor actor, Guid? owner, CancellationToken ct, bool admin = false)
    {
        if (owner == null || owner == actor.UserId) return;
        if (!await db.Memberships.AnyAsync(m => m.WorkspaceId == actor.WorkspaceId && m.UserId == owner &&
                m.Role != "Viewer" && (!admin || m.Role != "Member"), ct))
            throw new RuleException(400, admin ? "Choose an admin of this workspace." : "Choose a member of this workspace.");
    }

    /// <summary>
    /// The others who take things on here. What belongs to none of them waits for everyone: it has no owner, or one who left.
    /// </summary>
    /// <param name="admins">For what only admins see.</param>
    public static IQueryable<Guid> Others(IXygnalDbContext db, Actor actor, bool admins = false) => db.Memberships
        .Where(m => m.WorkspaceId == actor.WorkspaceId && m.UserId != actor.UserId && m.Role != "Viewer" && (!admins || m.Role != "Member"))
        .Select(m => m.UserId);

    /// <summary>
    /// Tells the new owner, once the change is saved. They find it in the app either way, so without Accounts there is no
    /// message. Nor is there one for what they, or an API key, did.
    /// </summary>
    /// <param name="what">It follows "assigned you", such as “the match “Call for talks””.</param>
    /// <param name="page">The page of the workspace that shows it.</param>
    /// <param name="key">The same for the same change.</param>
    public async Task TellAsync(Actor actor, Guid? owner, string what, string page, string key, CancellationToken ct)
    {
        if (owner == null || owner == actor.UserId || actor.IsDelegated) return;
        var people = await db.Accounts.AsNoTracking().Where(a => a.Id == owner || a.Id == actor.UserId).ToListAsync(ct);
        var workspace = await db.Workspaces.Where(w => w.Id == actor.WorkspaceId).Select(w => w.Name).SingleOrDefaultAsync(ct);
        if (people.Find(a => a.Id == owner) is not { } person || people.Find(a => a.Id == actor.UserId) is not { } sender) return;
        try
        {
            await email.SendAsync(new AppEmail(person.Sub, EmailKind.Activity, $"{sender.Name} assigned you {what}", key)
            {
                Intro = $"It’s in the workspace {workspace}.",
                Action = new("Open it", $"{app.PublicUrl}/w/{Uri.EscapeDataString(actor.Slug)}/{page}")
            }, ct);
        }
        catch (AccountsUnavailableException e)
        {
            logger.LogWarning(e, "Couldn't tell a member what was assigned to them");
        }
    }
}
