using Xygnal.Domain.Actions;

namespace Xygnal.Application.Actions;

public sealed record ActionDraft(Guid ProductId, string Title, string? Body = null, string? Channel = null,
    string? Destination = null, Guid? OpportunityId = null, Guid? CampaignId = null, Guid? OwnerId = null,
    DateTimeOffset? DueAt = null, decimal Cost = 0, string? Currency = null, Guid? ConnectionId = null,
    string? Audience = null, Guid? ReplyToId = null, Guid? ContactId = null, string? Subject = null,
    string? AltText = null, string? ImageBase64 = null, int? Revision = null);

public sealed record ActionView(Guid Id, Guid ProductId, Guid? OpportunityId, Guid? CampaignId, string Title,
    string Body, string Channel, string? Destination, Guid? OwnerId, DateTimeOffset? DueAt,
    decimal Cost, int Minutes, string Currency, Guid? ConnectionId, string? Author, string? Audience, Guid? ReplyToId,
    Guid? ContactId, string? Subject, string? AltText, string? ImageDigest, int Revision, string Status,
    string? Evidence, string? Receipt, string? Problem, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public static ActionView From(WorkItem w) => new(w.Id, w.ProductId, w.OpportunityId, w.CampaignId,
        w.Title, w.Body, w.Channel, w.Destination, w.OwnerId, w.DueAt, w.Cost, w.Minutes, w.Currency,
        w.ConnectionId, w.Author, w.Audience, w.ReplyToId, w.ContactId, w.Subject, w.AltText, w.ImageDigest,
        w.Revision, w.Status, w.Evidence, w.Receipt, w.Problem, w.CreatedAt, w.UpdatedAt);
}

public sealed record ActionDecision(int Revision, string? Evidence = null, string? PreviewToken = null, int Minutes = 0);
public sealed record ActionPreview(ActionView Action, string PreviewToken, DateTimeOffset ExpiresAt,
    string? Recipient, string FinalBody, string? UnsubscribeUrl, string AccountId, string Endpoint);

public sealed record ActionChangeView(int Revision, DateTimeOffset At, string Title, string Body, string Status,
    string? Destination, string? ImageDigest);

public sealed record GrantInput(Guid ProductId, string Channel, string Token, DateTimeOffset ExpiresAt,
    string? Author = null, string? WebhookSecret = null, bool CanPublish = false, Guid? WebhookId = null);

public sealed record ConnectedAccount(Guid Id, string Author, bool CanRead, bool CanPublish);
public sealed record ConnectionView(Guid Id, Guid ProductId, string Channel, string Author, DateTimeOffset ExpiresAt,
    bool IsTeam, bool CanRead, bool CanPublish, bool ConnectAgain, string? Webhook);
public sealed record ChannelView(string Channel, bool Oauth, bool Enabled, string? Reason);
public sealed record ConnectionList(IReadOnlyList<ConnectionView> Items, string? NextCursor, IReadOnlyList<ChannelView> Channels);

public sealed record StartLogin(Guid ProductId, string Channel, DateTimeOffset ExpiresAt, bool CanPublish);
