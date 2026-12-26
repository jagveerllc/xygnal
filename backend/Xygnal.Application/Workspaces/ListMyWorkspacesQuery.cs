using Jagveer.Platform.Runtime.Workspaces;
using Xygnal.Domain.Identity;

namespace Xygnal.Application.Workspaces;

/// <summary>The person's workspaces, the Personal one first. One whose plan doesn't include this app is listed too, and says so.</summary>
/// <param name="Subject">The person's ID in Accounts.</param>
public sealed record ListMyWorkspacesQuery(string Subject) : IRequest<IReadOnlyList<WorkspaceView>>;

/// <param name="Limits">Null is unlimited.</param>
public sealed record EntitlementsView(string Tier, IEnumerable<string> Features, IReadOnlyDictionary<string, int?> Limits, bool Included);

/// <param name="Kind"><c>Personal</c> or <c>Team</c>.</param>
public sealed record WorkspaceView(Guid Id, string ExternalId, string Slug, string Name, string Kind, string Role, EntitlementsView Entitlements)
{
    public static WorkspaceView From(Workspace workspace, string role, DateTimeOffset now)
    {
        var plan = WorkspaceEntitlements.Read(workspace.Plan, now);
        return new(workspace.Id, workspace.ExternalId, workspace.Slug, workspace.Name,
            workspace.PersonalOwnerId == null ? "Team" : "Personal", role, new(plan.Tier, plan.Features, plan.Limits, plan.Included));
    }
}

public sealed class ListMyWorkspacesQueryHandler(IXygnalDbContext db, TimeProvider clock)
    : IRequestHandler<ListMyWorkspacesQuery, IReadOnlyList<WorkspaceView>>
{
    public async Task<IReadOnlyList<WorkspaceView>> Handle(ListMyWorkspacesQuery request, CancellationToken ct)
    {
        var rows = await (from member in db.Memberships.AsNoTracking()
                          join account in db.Accounts on member.UserId equals account.Id
                          join workspace in db.Workspaces on member.WorkspaceId equals workspace.Id
                          where account.Sub == request.Subject && workspace.DeletedAt == null
                          orderby workspace.PersonalOwnerId == null, workspace.Name, workspace.Id
                          select new { workspace, member.Role }).ToListAsync(ct);
        return [.. rows.Select(row => WorkspaceView.From(row.workspace, row.Role, clock.GetUtcNow()))];
    }
}
