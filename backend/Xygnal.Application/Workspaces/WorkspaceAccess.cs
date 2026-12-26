using Jagveer.Platform.Runtime.SignIn;
using Jagveer.Platform.Runtime.Workspaces;
using Xygnal.Domain.Identity;

namespace Xygnal.Application.Workspaces;

/// <summary>What a person may do now, for work that happens without a request of theirs.</summary>
public interface IAuthority
{
    /// <summary>
    /// The member's access to a workspace that includes this app, or null when they have none. It may ask Accounts, so
    /// call it before a transaction.
    /// </summary>
    /// <exception cref="AccountsUnavailableException">What they may do isn't known now. Try again later, and change nothing.</exception>
    Task<Actor?> ResolveAsync(Guid workspaceId, Guid userId, CancellationToken ct);
}

/// <summary>Reads people's roles and plans from the copy that sign-in keeps up to date.</summary>
public sealed class WorkspaceAccess(IXygnalDbContext db, WorkspaceRefresh refresh, TimeProvider clock) : IAuthority
{
    /// <summary>Makes <paramref name="actor"/> the person in the workspace with this slug or ID in Accounts.</summary>
    /// <param name="scopes">What an API key or a connected assistant is allowed. Null for the person.</param>
    /// <exception cref="RuleException">404: there is no such workspace, or they aren't in it.</exception>
    /// <exception cref="ProductNotIncludedException">403</exception>
    public async Task FillAsync(Actor actor, string sub, string? slug, string? workspaceId, IEnumerable<string>? scopes, CancellationToken ct)
    {
        var place = await Places(sub).Where(p => (slug == null || p.Workspace.Slug == slug) &&
            (workspaceId == null || p.Workspace.ExternalId == workspaceId)).FirstOrDefaultAsync(ct);
        if (place == null) throw new RuleException(404, "Workspace not found.");
        Fill(actor, place);
        actor.Plan.RequireIncluded();
        if (scopes == null) return;
        actor.IsDelegated = true;
        actor.Scopes = scopes.Where(scope => scope == "read" || actor.IsMember).ToHashSet(StringComparer.Ordinal);
    }

    public async Task<Actor?> ResolveAsync(Guid workspaceId, Guid userId, CancellationToken ct)
    {
        if (await db.Accounts.Where(a => a.Id == userId).Select(a => a.Sub).SingleOrDefaultAsync(ct) is not { } sub) return null;
        await refresh.RefreshAsync(sub, ct);
        if (await Places(sub).SingleOrDefaultAsync(p => p.Workspace.Id == workspaceId, ct) is not { } place) return null;
        // The plan that was known has ended, and Accounts hasn't said yet what comes after it. That takes nothing away.
        if (WorkspaceEntitlements.Read(place.Workspace.Plan, DateTimeOffset.MinValue).ValidUntil <= clock.GetUtcNow())
            throw new AccountsUnavailableException();
        var actor = new Actor();
        Fill(actor, place);
        return actor.Plan.Included ? actor : null;
    }

    private sealed class Place
    {
        public required Workspace Workspace { get; init; }
        public required Guid UserId { get; init; }
        public required string Sub { get; init; }
        public required string Role { get; init; }
    }

    private IQueryable<Place> Places(string sub) =>
        from member in db.Memberships.AsNoTracking()
        join account in db.Accounts on member.UserId equals account.Id
        join workspace in db.Workspaces on member.WorkspaceId equals workspace.Id
        where account.Sub == sub && workspace.DeletedAt == null
        select new Place { Workspace = workspace, UserId = account.Id, Sub = account.Sub, Role = member.Role };

    private void Fill(Actor actor, Place place)
    {
        actor.UserId = place.UserId;
        actor.Subject = place.Sub;
        actor.WorkspaceId = place.Workspace.Id;
        actor.ExternalId = place.Workspace.ExternalId;
        actor.Slug = place.Workspace.Slug;
        actor.Role = place.Role;
        actor.IsPersonal = place.Workspace.PersonalOwnerId != null;
        actor.Plan = WorkspaceEntitlements.Read(place.Workspace.Plan, clock.GetUtcNow());
    }
}
