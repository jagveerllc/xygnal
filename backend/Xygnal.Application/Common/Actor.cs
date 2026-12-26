using Jagveer.Platform.Runtime.Workspaces;

namespace Xygnal.Application.Common;

/// <summary>
/// Who is asking, and what they may do in the workspace. Only <see cref="Workspaces.WorkspaceAccess"/> fills it in.
/// </summary>
public sealed class Actor
{
    public Guid WorkspaceId { get; set; }
    public Guid UserId { get; set; }

    /// <summary>The person's ID in Accounts.</summary>
    public string Subject { get; set; } = "";

    /// <summary>The workspace's ID in Accounts.</summary>
    public string ExternalId { get; set; } = "";
    public string Slug { get; set; } = "";
    public string Role { get; set; } = "Viewer";
    public WorkspaceEntitlements Plan { get; set; } = WorkspaceEntitlements.NotIncluded;

    /// <summary>The workspace is the person's own, so nobody else can review what they do.</summary>
    public bool IsPersonal { get; set; }
    public bool IsAdmin => Role is "Admin" or "Owner";
    public bool IsMember => IsAdmin || Role == "Member";

    /// <summary>An API key or a connected assistant acts for the person, within <see cref="Scopes"/>.</summary>
    public bool IsDelegated { get; set; }
    public HashSet<string> Scopes { get; set; } = [];
    public bool Allows(string scope) => !IsDelegated || Scopes.Contains(scope);
}
