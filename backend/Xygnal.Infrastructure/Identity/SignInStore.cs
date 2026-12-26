using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.SignIn;
using Jagveer.Platform.Runtime.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Domain.Identity;

namespace Xygnal.Infrastructure.Identity;

/// <summary>
/// Keeps people, their workspaces and their roles as Accounts last said. It has a context of its own, because it can run in
/// the middle of other work.
/// </summary>
public sealed class SignInStore(IServiceScopeFactory scopes, TimeProvider clock) : ISignInStore
{
    private const int MaxNameLength = 100;

    public Task SaveAsync(SignedInPerson person, SignedInWorkspaces? workspaces, CancellationToken ct) =>
        SaveAsync(person.Sub, person.Name is { Length: > MaxNameLength } name ? name[..MaxNameLength] : person.Name, workspaces, create: true, ct);

    public Task SaveWorkspacesAsync(string sub, SignedInWorkspaces workspaces, CancellationToken ct) =>
        SaveAsync(sub, null, workspaces, create: false, ct);

    private async Task SaveAsync(string sub, string? name, SignedInWorkspaces? workspaces, bool create, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XygnalDbContext>();
        var known = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Sub == sub, ct);
        if (known == null && !create) return;
        if (known != null && !IsNews(known, workspaces))
        {
            // Every new token has a new time, and mostly the same workspaces.
            var at = workspaces?.IssuedAt > known.WorkspacesAt ? workspaces.IssuedAt : known.WorkspacesAt;
            if ((name ?? known.Name) != known.Name || at != known.WorkspacesAt)
                await db.Accounts.Where(a => a.Id == known.Id && a.WorkspacesAt <= at).ExecuteUpdateAsync(set => set
                    .SetProperty(a => a.Name, name ?? known.Name).SetProperty(a => a.WorkspacesAt, at), ct);
            return;
        }

        await using var tx = await db.BeginIdentityWriteAsync(ct);
        // They may have been deleted while this waited, and a deletion erases only once.
        if (await db.Set<DeletedAccount>().AnyAsync(d => d.Subject == sub, ct)) throw new AccountDeletedException();
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Sub == sub, ct)
            ?? db.Accounts.Add(new() { Sub = sub, Name = "Builder", CreatedAt = clock.GetUtcNow() }).Entity;
        account.Name = name ?? account.Name;
        if (IsNews(account, workspaces)) await SaveWorkspacesAsync(db, account, workspaces!, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static bool IsNews(Account account, SignedInWorkspaces? workspaces) =>
        workspaces != null && workspaces.IssuedAt >= account.WorkspacesAt && workspaces.Hash != account.WorkspacesHash;

    private async Task SaveWorkspacesAsync(XygnalDbContext db, Account account, SignedInWorkspaces news, CancellationToken ct)
    {
        (account.WorkspacesAt, account.WorkspacesHash) = (news.IssuedAt, news.Hash);
        var ids = news.Entries.Select(e => e.Id).ToArray();
        var known = await db.Workspaces.Where(w => ids.Contains(w.ExternalId)).ToDictionaryAsync(w => w.ExternalId, ct);
        var roles = new Dictionary<Guid, string>();
        foreach (var entry in news.Entries)
        {
            if (!known.TryGetValue(entry.Id, out var workspace))
                workspace = db.Workspaces.Add(new()
                {
                    ExternalId = entry.Id, PersonalOwnerId = entry.Kind == "personal" ? account.Id : null,
                    Revision = entry.Revision, CreatedAt = clock.GetUtcNow()
                }).Entity;
            if (entry.Revision >= workspace.Revision) Update(workspace, entry);
            if (workspace.DeletedAt == null) roles[workspace.Id] = entry.Role;
        }

        var members = await db.Memberships.Where(m => m.UserId == account.Id).ToListAsync(ct);
        foreach (var member in members)
            if (roles.Remove(member.WorkspaceId, out var role)) member.Role = role;
            else
            {
                db.Memberships.Remove(member);
                db.Views.RemoveRange(await db.Views.Where(v => v.WorkspaceId == member.WorkspaceId &&
                    v.UserId == account.Id && !v.Shared).ToListAsync(ct));
            }
        db.Memberships.AddRange(roles.Select(r => new Membership { WorkspaceId = r.Key, UserId = account.Id, Role = r.Value }));
    }

    private static void Update(Workspace workspace, ClaimedWorkspace entry)
    {
        // Deleting a Team raises its revision too. So only news from after that brings a restored one back.
        if (workspace.DeletedAt != null && entry.Revision == workspace.Revision) return;
        workspace.DeletedAt = null;
        (workspace.Slug, workspace.Name, workspace.Revision) = (entry.Slug, entry.Name, entry.Revision);
        workspace.Plan = entry.Entitlements.Serialize();
    }
}
