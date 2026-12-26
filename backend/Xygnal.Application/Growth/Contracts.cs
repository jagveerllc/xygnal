using System.Text.Json.Serialization;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

public sealed record CampaignView(Guid Id, Guid WorkspaceId, Guid ProductId, string Name, string Goal, DateOnly? LaunchOn, int Revision)
{
    public static CampaignView Of(Campaign c) => new(c.Id, c.WorkspaceId, c.ProductId, c.Name, c.Goal, c.LaunchOn, c.Revision);
}

public sealed record CampaignLinkView(Guid Id, Guid ProductId, Guid CampaignId, Guid? ActionId, string Url)
{
    public static CampaignLinkView Of(CampaignLink link) => new(link.Id, link.ProductId, link.CampaignId, link.ActionId,
        link.LandingPage + "?xygnal=" + link.Reference);
}

public sealed record ContactView(Guid Id, Guid WorkspaceId, Guid ProductId, string Name, string Email, string Source,
    Guid? OwnerId, Guid? OpportunityId, string Stage, DateTimeOffset? FollowUpAt, DateTimeOffset UpdatedAt, bool Consent, string Purpose, int Revision)
{
    public static ContactView Of(Contact c) => new(c.Id, c.WorkspaceId, c.ProductId, c.Name, c.Email, c.Source, c.OwnerId,
        c.OpportunityId, c.Stage, c.FollowUpAt, c.UpdatedAt, c.Consent, c.Purpose, c.Revision);
}

public sealed record ContactEntryView(DateTimeOffset At, string Kind, string Detail);

/// <param name="Match">The title of the match through which they met, while it is shown.</param>
/// <param name="Actions">What was planned for them or for that match.</param>
public sealed record ContactDetail(ContactView Contact, IReadOnlyList<ContactEntryView> History, string? Match,
    IReadOnlyList<ContactActionView> Actions);
public sealed record ContactActionView(Guid Id, string Title, string Status, DateTimeOffset? DueAt);

public sealed record EventKeyView(Guid Id, Guid ProductId, DateTimeOffset IssuedAt, int Revision);
public sealed record IssuedKey(Guid Id, string Secret, int Revision);
public sealed record EventReceipt(bool Duplicate);

public sealed record CampaignRequest(Guid ProductId, string Name, string Goal, int Revision = 0, DateOnly? LaunchOn = null);
public sealed record LinkRequest(Guid CampaignId, Guid? ActionId = null);
public sealed record KeyRequest(Guid ProductId, int Revision = 0);
public sealed record ContactRequest(Guid ProductId, string Name, string Email, string Source,
    string? Stage = null, Guid? OwnerId = null, DateTimeOffset? FollowUpAt = null,
    bool Consent = false, string? Proof = null, Guid? OpportunityId = null);
public sealed record ContactImport(Guid ProductId, string Data, Dictionary<string, string>? Mapping = null, bool Preview = true);

/// <param name="Duplicates">Rows whose address the product, or an earlier row, already has. They change nothing.</param>
public sealed record ContactImportResult(int Created, int Duplicates, IReadOnlyList<RowError> Errors,
    IReadOnlyList<ContactRequest> Items);
public sealed record ContactUpdate(int Revision, string Name, string Stage, Guid? OwnerId = null,
    DateTimeOffset? FollowUpAt = null, string? Email = null);
public sealed record ConsentRequest(int Revision, bool Consent, string Proof);
public sealed record NoteRequest(int Revision, string Detail);
public sealed record OutcomeRequest(Guid ActionId, string Kind, int Count, Guid IdempotencyKey,
    int Minutes = 0, long SpendCents = 0, long RevenueCents = 0, DateTimeOffset? OccurredAt = null,
    string? Note = null, Guid? Replaces = null);
public sealed record OutcomeReceipt(Guid ActionId, Guid IdempotencyKey, bool Duplicate);
public sealed record OutcomeView(Guid Id, Guid ActionId, string Action, string Kind, int Count, DateTimeOffset OccurredAt,
    string? Note, int Minutes, long SpendCents, long RevenueCents, DateTimeOffset CreatedAt, DateTimeOffset? ReplacedAt,
    Guid? ReplacedBy);
public sealed record ManualTotal(string Kind, long Count);
public sealed record AnalyticsRow(Guid ProductId, Guid? CampaignId, Guid? ActionId, string Channel,
    long Minutes, long SpendCents, long Visits, long VerifiedActivations, long VerifiedSignups,
    long VerifiedRevenueCents, IReadOnlyList<ManualTotal> Manual, long ManualRevenueCents,
    long FirstTouchActivations, long UnknownActivations);
public sealed record Analytics(DateTimeOffset From, DateTimeOffset To, bool Sample, IReadOnlyList<AnalyticsRow> Rows);

/// <param name="ActionId">Null for one that this person can't open. It has no title of its own then.</param>
/// <param name="Kind">One of the directory's kinds or <c>post</c>. Null: it came from no match.</param>
/// <param name="DoneAt">Null when it was done outside the period, which has results of it.</param>
public sealed record ReportRow(Guid? ActionId, Guid ProductId, string Product, string? Kind, string Title, string? Url,
    DateTimeOffset? DoneAt, long Minutes, long SpendCents, long SalesCents, IReadOnlyList<ManualTotal> Results);

/// <summary>What a product reported itself.</summary>
public sealed record VerifiedTotal(Guid ProductId, long Visits, long Signups, long Activations, long SalesCents);
public sealed record Report(DateTimeOffset From, DateTimeOffset To, IReadOnlyList<ReportRow> Rows, IReadOnlyList<VerifiedTotal> Verified);

// A closed schema is deliberate. An event is a milestone, never an analytics properties bag.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Milestone(Guid EventId, string Kind, DateTimeOffset OccurredAt, bool Consent,
    string? Reference = null, DateTimeOffset? TouchedAt = null,
    string? FirstReference = null, DateTimeOffset? FirstTouchedAt = null,
    long? AmountCents = null, string? Currency = null, Guid? SaleId = null);
