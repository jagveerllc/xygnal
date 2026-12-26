namespace Xygnal.Application.Members;

/// <param name="Me">The person who asks.</param>
/// <param name="Admin">They may see contacts.</param>
public sealed record MemberView(Guid Id, string Name, bool Me, bool Admin);

/// <summary>Who can take something on: the workspace's members who have opened the app, without viewers.</summary>
public sealed record ListMembersQuery(Actor Actor) : IRequest<IReadOnlyList<MemberView>>;

public sealed class ListMembersQueryHandler(IXygnalDbContext db) : IRequestHandler<ListMembersQuery, IReadOnlyList<MemberView>>
{
    public async Task<IReadOnlyList<MemberView>> Handle(ListMembersQuery request, CancellationToken ct)
    {
        var actor = request.Actor;
        Rules.Require(!actor.IsDelegated);
        return await (from member in db.Memberships
                      join account in db.Accounts on member.UserId equals account.Id
                      where member.WorkspaceId == actor.WorkspaceId && member.Role != "Viewer"
                      orderby account.Name, account.Id
                      select new MemberView(account.Id, account.Name, account.Id == actor.UserId, member.Role != "Member"))
            .ToListAsync(ct);
    }
}
