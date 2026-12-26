namespace Xygnal.Domain.Identity;

/// <summary>The private address through which a person's calendar reads a workspace's dates. Each person has one at most.</summary>
public sealed class CalendarLink
{
    public Guid WorkspaceId { get; set; }
    public Guid UserId { get; set; }
    public required string Hash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
