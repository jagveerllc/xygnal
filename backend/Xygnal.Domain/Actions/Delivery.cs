namespace Xygnal.Domain.Actions;

public sealed class ChannelGrant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid CreatedBy { get; set; }
    public string Channel { get; set; } = "";
    public string Author { get; set; } = "";
    public string ProviderId { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string? ProtectedWebhook { get; set; }
    public bool IsTeam { get; set; }
    public bool CanRead { get; set; }
    public bool CanPublish { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

// At most one outbound attempt per work item. A crash after the dispatch boundary
// requires reconciliation. A fresh approval never retries an uncertain operation.
public sealed class Delivery
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid WorkItemId { get; set; }
    public Guid ApproverId { get; set; }
    public string Fingerprint { get; set; } = "";
    public DateTimeOffset ApprovedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public int Slot { get; set; }
}

public sealed class DeliveryEvent
{
    public Guid WorkspaceId { get; set; }
    public Guid ConnectionId { get; set; }
    public string MessageId { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

public sealed class MessageCounter
{
    public Guid WorkspaceId { get; set; }
    public int Month { get; set; }
    public int Count { get; set; }
}
