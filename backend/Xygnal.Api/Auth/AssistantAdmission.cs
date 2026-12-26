using System.Security.Claims;
using Jagveer.Platform.Accounts.Client;
using Jagveer.Platform.Contracts.Accounts;
using Jagveer.Platform.Runtime.Workspaces;

namespace Xygnal.Api.Auth;

/// <summary>Lets in an assistant that was connected in Accounts when Xygnal knows its person and their workspace.</summary>
internal sealed class AssistantAdmission(XygnalDbContext db, TimeProvider clock) : IConnectionAdmission
{
    /// <summary>How Accounts names what a connection may do.</summary>
    public const string PermissionPrefix = "xygnal.";

    public async Task<IEnumerable<Claim>?> AdmitAsync(Connection connection, ClaimedWorkspace workspace, CancellationToken ct)
    {
        var known = await (from member in db.Memberships.AsNoTracking()
                           join account in db.Accounts on member.UserId equals account.Id
                           join place in db.Workspaces on member.WorkspaceId equals place.Id
                           where account.Sub == connection.AccountSub && place.ExternalId == workspace.Id && place.DeletedAt == null
                           select new { member.Role, place.Revision, place.Plan }).SingleOrDefaultAsync(ct);
        if (known == null) return null;
        workspace.Require("Xygnal", known.Role, known.Revision, WorkspaceEntitlements.Read(known.Plan, clock.GetUtcNow()));
        return [];
    }
}
