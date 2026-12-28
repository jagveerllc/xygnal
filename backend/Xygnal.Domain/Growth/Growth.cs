using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Xygnal.Domain.Growth;

public sealed class Campaign
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public string Name { get; set; } = "";
    public string Goal { get; set; } = "";

    /// <summary>The day that the campaign leads up to. Its places are planned around it.</summary>
    public DateOnly? LaunchOn { get; set; }
    public int Revision { get; set; } = 1;
}

public sealed class Contact
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Source { get; set; } = "";
    public Guid? OwnerId { get; set; }

    /// <summary>The match through which they met.</summary>
    public Guid? OpportunityId { get; set; }
    public string Stage { get; set; } = "";
    public DateTimeOffset? FollowUpAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public bool Consent { get; set; }
    public string Purpose => "marketing-email";
    public int Revision { get; set; } = 1;
    [JsonIgnore] public string OptOutToken { get; set; } = RandomNumberGenerator.GetHexString(64);
    // Never join consent or identity across products, even in the same workspace. Only an opt-out counts for all of them.
    [JsonIgnore] public string AddressKey { get; set; } = "";
}

public sealed class JourneyEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid ContactId { get; set; }
    public Guid? ActorId { get; set; }
    public DateTimeOffset At { get; set; }
    public string Kind { get; set; } = "";
    public string Detail { get; set; } = "";
}

// Survives its contact and its product, until the workspace goes. Never retain the address, name, message or consent
// evidence here.
public sealed class EmailSuppression
{
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public string AddressKey { get; set; } = "";
    public bool Permanent { get; set; }
    /// <summary>When it was last said. Only a later yes counts.</summary>
    public DateTimeOffset At { get; set; }
}

public sealed class CampaignLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid CampaignId { get; set; }
    public Guid? ActionId { get; set; }
    public string Reference { get; set; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_');
    public string LandingPage { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DisabledAt { get; set; }
}

public sealed class ManualOutcome
{
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public Guid ActionId { get; set; }
    public Guid ActorId { get; set; }
    public string Kind { get; set; } = "";
    public int Count { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string Digest { get; set; } = "";
    public int Minutes { get; set; }
    public long SpendCents { get; set; }
    public long RevenueCents { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Since then it doesn't count anymore. It stays as the history of <see cref="ReplacedBy"/>.</summary>
    public DateTimeOffset? ReplacedAt { get; set; }

    /// <summary>The corrected result, or null when it was removed.</summary>
    public Guid? ReplacedBy { get; set; }
}

public sealed class EventKey
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid OwnerId { get; set; }
    [JsonIgnore] public string ProtectedSecret { get; set; } = "";
    public DateTimeOffset IssuedAt { get; set; }
    public int Revision { get; set; } = 1;
}

// No IP, visitor ID, user identity, raw payload or contact foreign key.
public sealed class ProductEvent
{
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid EventId { get; set; }
    public string Kind { get; set; } = "";
    public string Digest { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public Guid? FirstLinkId { get; set; }
    public Guid? LastLinkId { get; set; }
    public string Attribution { get; set; } = "";
    public long AmountCents { get; set; }
    public Guid? SaleId { get; set; }
    public long RefundedCents { get; set; }
    public int Revision { get; set; } = 1;
}

public sealed class EventUsage
{
    public Guid WorkspaceId { get; set; }
    public int Month { get; set; }
    public long Used { get; set; }
}
