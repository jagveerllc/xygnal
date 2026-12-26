namespace Xygnal.Domain.Discovery;

public sealed class Source
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid AuthorId { get; set; }
    public string Key { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Url { get; set; }
    public bool AllowExport { get; set; }
    public string? ProtectedSecret { get; set; }
    public DateTimeOffset AuthorizedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public string Terms { get; set; } = "v1";
    public string Status { get; set; } = "pending";
    public DateTimeOffset? LastSuccessAt { get; set; }
    public DateTimeOffset? NextRunAt { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public Guid? Lease { get; set; }
    public int Failures { get; set; }
    public int IntervalHours { get; set; } = 24;
    public string? ETag { get; set; }
    public DateTimeOffset? ModifiedAt { get; set; }
    public string? Message { get; set; }
    public int ItemCount { get; set; }
    public int Revision { get; set; } = 1;
}

public sealed class Signal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid SourceId { get; set; }
    public Guid OpportunityId { get; set; }
    public string Key { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string? Url { get; set; }
    public string? Origin { get; set; }
    public DateOnly? Deadline { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public DateTimeOffset? SourceUpdatedAt { get; set; }
    public int Revision { get; set; } = 1;
}

public sealed class SignalRevision
{
    public Guid WorkspaceId { get; set; }
    public Guid SignalId { get; set; }
    public int Revision { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string? Url { get; set; }
    public DateOnly? Deadline { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
}

public sealed class Opportunity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public string Key { get; set; } = "";
    /// <summary>What the directory says it is, such as <c>event</c> or <c>podcast</c>. Null: a post.</summary>
    public string? Kind { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string? Url { get; set; }
    public DateOnly? Deadline { get; set; }
    public int Score { get; set; }
    /// <summary>
    /// What the AI model made of the evidence: 3 asks for the product, 2 is a place to join in, 0 is neither. Null: it
    /// hasn't looked, and the words decide.
    /// </summary>
    public int? Fit { get; set; }

    /// <summary>Why, in the model's words about a stranger's post. As untrusted as the post itself.</summary>
    public string? FitReason { get; set; }

    /// <summary>The AI model may still look at the evidence as it is now.</summary>
    public bool Unjudged { get; set; }
    public DateTimeOffset? JudgedAt { get; set; }
    public string Recommendation { get; set; } = "investigate";
    public string Reason { get; set; } = "";
    public string NextStep { get; set; } = "";
    public string Status { get; set; } = "new";
    public Guid? OwnerId { get; set; }
    public DateTimeOffset? SnoozeUntil { get; set; }
    public DateOnly? VerifiedDeadline { get; set; }
    public string? TimeZone { get; set; }
    public string? VerifiedUrl { get; set; }
    public bool Conflict { get; set; }
    public bool AllowExport { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    /// <summary>When the evidence gets too old to keep its score. Null once it is.</summary>
    public DateTimeOffset? StaleAt { get; set; }
    public int SignalCount { get; set; }
    public Guid? MergedInto { get; set; }

    /// <summary>When its first evidence came in.</summary>
    public DateTimeOffset FoundAt { get; set; }

    /// <summary>The workspace's channel was told that it is new.</summary>
    public bool Announced { get; set; }

    /// <summary>The deadline that the workspace's channel was reminded of.</summary>
    public DateOnly? RemindedOf { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public int Revision { get; set; } = 1;
}

public sealed class ReviewEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid OpportunityId { get; set; }
    public Guid By { get; set; }
    public DateTimeOffset At { get; set; }
    public string Decision { get; set; } = "";
    public string? Reason { get; set; }
}

public sealed class SavedView
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid UserId { get; set; }
    public Guid? ProductId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The list in Explore that it filters.</summary>
    public string Tab { get; set; } = "opportunities";
    public string? Q { get; set; }
    public string? Status { get; set; }
    public string? Kind { get; set; }
    public bool Shared { get; set; }
}
