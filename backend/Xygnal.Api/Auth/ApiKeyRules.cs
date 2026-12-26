using Xygnal.Application.Workspaces;
using Jagveer.Platform.Runtime.Keys;

namespace Xygnal.Api.Auth;

/// <summary>What people's API keys may do. <see cref="ActorMiddleware"/> has found out who asks, and in which workspace.</summary>
internal sealed class ApiKeyRules(Actor actor, XygnalDbContext db, WorkspaceAccess access) : IApiKeyRules
{
    /// <summary>What a key or a connected assistant may be allowed to do. Each has the first.</summary>
    public static readonly string[] Scopes = ["read", "triage", "drafts", "outcomes"];

    public async Task<KeyPermit?> FindAsync(string sub, string workspace, bool making, CancellationToken ct)
    {
        // Administrators may be listing keys owned by other people. Resolve the owner's current
        // membership without replacing the request actor or crossing into a workspace with a reused slug.
        if (workspace != actor.Slug || string.IsNullOrEmpty(actor.ExternalId)) return null;
        var owner = new Actor();
        try { await access.FillAsync(owner, sub, workspace, actor.ExternalId, null, ct); }
        catch (RuleException error) when (error.Status == 404) { return null; }
        if (making) owner.Plan.RequireFeature("agents", "This workspace's plan doesn't include API keys.");
        return new(owner.ExternalId, owner.IsMember ? Scopes : Scopes[..1], owner.IsAdmin);
    }

    public async Task<IReadOnlyDictionary<string, string>> ReadNamesAsync(IReadOnlyCollection<string> subs, CancellationToken ct) =>
        await db.Accounts.Where(a => subs.Contains(a.Sub)).ToDictionaryAsync(a => a.Sub, a => a.Name, ct);
}
