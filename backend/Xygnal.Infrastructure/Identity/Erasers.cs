using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.OutsideAccounts;
using Xygnal.Application.Actions;
using Xygnal.Domain.Identity;

namespace Xygnal.Infrastructure.Identity;

/// <summary>
/// Erases a person's Personal workspace and everything that is theirs. Records they made in a Team stay with the Team, and
/// what ran with their access there stops.
/// </summary>
public sealed class AccountEraser(XygnalDbContext db, IOutsideAccounts accounts, TimeProvider clock) : IAccountEraser
{
    public async Task EraseAsync(string sub, CancellationToken ct)
    {
        await accounts.RemoveAsync(db.OutsideAccounts.Where(a => db.Accounts.Any(p => p.Sub == sub && p.Id == a.ConnectedBy)), ct);
        await using var tx = await db.BeginIdentityWriteAsync(ct);
        if (await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Sub == sub, ct) is not { Id: var id }) return;
        var now = clock.GetUtcNow();
        await db.Workspaces.Where(w => w.PersonalOwnerId == id).ExecuteDeleteAsync(ct);
        await db.Views.Where(v => !v.Shared && v.UserId == id).ExecuteDeleteAsync(ct);
        await db.EventKeys.Where(k => k.OwnerId == id).ExecuteDeleteAsync(ct);
        await db.ChannelGrants.Where(c => c.CreatedBy == id).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.RevokedAt, c => c.RevokedAt ?? now)
            .SetProperty(c => c.CanPublish, false).SetProperty(c => c.CanRead, false), ct);
        // A refresh that is running finds another revision and stores nothing.
        await db.Sources.Where(s => s.AuthorId == id).ExecuteUpdateAsync(set => set
            .SetProperty(s => s.ProtectedSecret, (string?)null).SetProperty(s => s.Lease, (Guid?)null)
            .SetProperty(s => s.LeaseUntil, (DateTimeOffset?)null).SetProperty(s => s.NextRunAt, (DateTimeOffset?)null)
            .SetProperty(s => s.Status, "paused").SetProperty(s => s.Message, "Reconnect with a current administrator.")
            .SetProperty(s => s.Revision, s => s.Revision + 1), ct);
        // Their API keys and memberships go with the account.
        await db.Accounts.Where(a => a.Id == id).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
    }
}

/// <summary>Erases a deleted Team. An empty row stays, so that an older sign-in can't create it again.</summary>
public sealed class TeamEraser(XygnalDbContext db, IOutsideAccounts accounts, TimeProvider clock) : ITeamEraser
{
    public async Task<IReadOnlyList<string>> ListAsync(string? after, int limit, CancellationToken ct) =>
        await db.Workspaces.Where(w => w.PersonalOwnerId == null && w.DeletedAt == null &&
                (after == null || string.Compare(w.ExternalId, after) > 0))
            .OrderBy(w => w.ExternalId).Select(w => w.ExternalId).Take(limit).ToListAsync(ct);

    public async Task EraseAsync(string workspaceId, long? revision, CancellationToken ct)
    {
        await accounts.RemoveAsync(db.OutsideAccounts.Where(a => db.ChannelGrants.Any(g => g.Id == a.OwnerId &&
            db.Workspaces.Any(w => w.Id == g.WorkspaceId && w.ExternalId == workspaceId && w.DeletedAt == null))), ct);
        await using var tx = await db.BeginIdentityWriteAsync(ct);
        var team = await db.Workspaces.AsNoTracking().SingleOrDefaultAsync(w => w.ExternalId == workspaceId, ct);
        if (team is not { DeletedAt: null }) return;
        await db.Workspaces.Where(w => w.Id == team.Id).ExecuteDeleteAsync(ct);
        db.Workspaces.Add(new Workspace
        {
            ExternalId = workspaceId, CreatedAt = team.CreatedAt, DeletedAt = clock.GetUtcNow(),
            Revision = Math.Max(team.Revision, revision ?? 0)
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
