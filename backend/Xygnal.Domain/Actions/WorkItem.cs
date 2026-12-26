namespace Xygnal.Domain.Actions;

/// <summary>A handoff unless ConnectionId explicitly binds a single channel identity.</summary>
public sealed class WorkItem
{
    /// <summary>What was meant to happen happened.</summary>
    public static readonly string[] Done = ["completed", "published", "accepted", "delivered", "checked"];

    /// <summary>It ended without that.</summary>
    public static readonly string[] Stopped = ["canceled", "failed", "bounced"];

    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid? OpportunityId { get; set; }
    public Guid? CampaignId { get; set; }
    public Guid? ContactId { get; set; }
    public Guid? ConnectionId { get; set; }
    public Guid CreatedBy { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Channel { get; set; } = "manual";
    public string? Destination { get; set; }
    public Guid? OwnerId { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public decimal Cost { get; set; }

    /// <summary>How long it took, as the person who finished it says.</summary>
    public int Minutes { get; set; }
    public string Currency { get; set; } = "USD";
    public string? Author { get; set; }
    public string? Audience { get; set; }
    public Guid? ReplyToId { get; set; }
    public string? Subject { get; set; }
    public string? ImageDigest { get; set; }
    public string? AltText { get; set; }
    public string Status { get; set; } = "draft";
    public string? OpenKey { get; set; }
    public string? Receipt { get; set; }
    public string? Evidence { get; set; }
    public string? Problem { get; set; }
    public int Revision { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When it was first <see cref="Done"/>. What changes later, such as its text when a source is deleted, doesn't move it.</summary>
    public DateTimeOffset? DoneAt { get; set; }

    public WorkChange Change(Guid? by, DateTimeOffset now, string status, string? problem = null)
    {
        Status = status;
        UpdatedAt = now;
        Revision++;
        Problem = problem;
        if (Done.Contains(status)) DoneAt ??= now;
        if (Done.Contains(status) || Stopped.Contains(status)) OpenKey = null;
        return new WorkChange
        {
            WorkspaceId = WorkspaceId, WorkItemId = Id, Revision = Revision, UserId = by,
            At = now, Status = status, Title = Title, Body = Body, Destination = Destination, ImageDigest = ImageDigest
        };
    }
}

public sealed class WorkChange
{
    public Guid WorkspaceId { get; set; }
    public Guid WorkItemId { get; set; }
    public int Revision { get; set; }
    public Guid? UserId { get; set; }
    public DateTimeOffset At { get; set; }
    public string Status { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? Destination { get; set; }
    public string? ImageDigest { get; set; }
}

public sealed class ActionMedia
{
    public Guid WorkspaceId { get; set; }
    public Guid WorkItemId { get; set; }
    public byte[] Jpeg { get; set; } = [];
}
