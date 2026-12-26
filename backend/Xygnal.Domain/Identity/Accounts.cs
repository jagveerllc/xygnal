namespace Xygnal.Domain.Identity;

/// <summary>A person who has signed in. Accounts says who they are and which workspaces they have.</summary>
public sealed class Account
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Sub { get; set; }
    public required string Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When Accounts gave the list of workspaces that is stored here. An older one changes nothing.</summary>
    public DateTimeOffset WorkspacesAt { get; set; }
    public string? WorkspacesHash { get; set; }
}

/// <summary>What a workspace's records belong to, with a copy of what Accounts says about it.</summary>
public sealed class Workspace
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string ExternalId { get; set; }

    /// <summary>The person a Personal workspace belongs to. Null for a Team.</summary>
    public Guid? PersonalOwnerId { get; set; }

    /// <summary>For addresses. Not unique here: a Team may take the slug that another one gave up a moment ago.</summary>
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>What the plan includes, as <c>WorkspaceEntitlements</c> writes it. Null when it doesn't include this app.</summary>
    public string? Plan { get; set; }

    /// <summary>Accounts raises it with every change of the slug, name or plan.</summary>
    public long Revision { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The Team was deleted and everything in it is gone. The row keeps older news from bringing it back.</summary>
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>A person's place in a workspace: <c>Owner</c>, <c>Admin</c>, <c>Member</c> or <c>Viewer</c>.</summary>
public sealed class Membership
{
    public Guid WorkspaceId { get; set; }
    public Guid UserId { get; set; }
    public required string Role { get; set; }
}
