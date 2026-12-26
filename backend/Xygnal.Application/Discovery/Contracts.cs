using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

public record SourceRequest(Guid ProductId, string Kind, string? Name = null, string? Url = null,
    bool Authorized = false, bool AllowExport = false, int RetentionDays = 90);
public record SourceChange(int Revision, string Name, bool AllowExport, int? RetentionDays = null);
public record ExpectedVersion(int Revision);
public record Review(int Revision, string Decision, string? Reason = null, Guid? OwnerId = null,
    DateTimeOffset? SnoozeUntil = null, DateOnly? Deadline = null, string? TimeZone = null,
    string? Url = null, Guid? TargetId = null);
public record SaveView(string Name, Guid? ProductId = null, string? Q = null, string? Status = null, bool Shared = false,
    string Tab = "opportunities", string? Kind = null);
public record ImportRequest(Guid ProductId, string Format, bool Preview = true, string? Title = null,
    string? Url = null, string? Text = null, DateOnly? Deadline = null, string? Data = null,
    Dictionary<string, string>? Mapping = null, string? Key = null, bool Withdrawn = false);
public record Observation(string Title, string? Text = null, string? Url = null, DateOnly? Deadline = null,
    string? Key = null, string? Group = null, string? Origin = null, DateTimeOffset? PublishedAt = null,
    DateTimeOffset? UpdatedAt = null, bool Withdrawn = false, string? Kind = null);
/// <param name="OpportunityId">For a request with one signal: the opportunity that has it. Null when a preview would add a new one.</param>
public record ImportResult(int Created, int Updated, int Duplicates, IReadOnlyList<RowError> Errors, IReadOnlyList<Observation> Items,
    Guid? OpportunityId = null);
public record SourceView(Guid Id, Guid ProductId, string Kind, string Name, string? Url, string Status,
    DateTimeOffset? LastSuccessAt, DateTimeOffset? NextRunAt, string? Message, int ItemCount, int Revision,
    bool AllowExport, DateTimeOffset? ExpiresAt, int IntervalHours, string? Secret = null);
public sealed class SignalView
{
    public Guid Id { get; init; }
    public Guid SourceId { get; init; }
    public Guid ProductId { get; init; }
    public Guid OpportunityId { get; init; }
    public string Title { get; init; } = "";
    public string Text { get; init; } = "";
    public string? Url { get; init; }
    public DateOnly? Deadline { get; init; }
    public string SourceName { get; init; } = "";
    public DateTimeOffset ObservedAt { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }
    public int Revision { get; init; }
    public string? Origin { get; init; }
}
public record SignalRevisionView(Guid WorkspaceId, Guid SignalId, int Revision, string Title, string Text, string? Url,
    DateOnly? Deadline, DateTimeOffset ObservedAt);
public record SavedViewView(Guid Id, Guid? ProductId, string Name, string Tab, string? Q, string? Status, string? Kind, bool Shared, bool CanDelete)
{
    public static SavedViewView Of(SavedView v, Actor actor) =>
        new(v.Id, v.ProductId, v.Name, v.Tab, v.Q, v.Status, v.Kind, v.Shared, v.UserId == actor.UserId || actor.IsAdmin);
}
public record DecisionView(DateTimeOffset At, Guid By, string Decision, string? Reason);
/// <param name="Kind">One of <see cref="StarterDirectory.Kinds"/>. Null: it is a post.</param>
/// <param name="ByAi">The AI model judged the fit and wrote <paramref name="Reason"/>.</param>
/// <param name="Progress">
/// <c>planned</c>: an action is open. <c>done</c>: they are all finished. <c>missed</c>: the deadline passed before that.
/// </param>
public record OpportunityView(Guid Id, Guid ProductId, string? Kind, string Title, string Text, string? Url, DateOnly? Deadline, int Score,
    string Recommendation, string Reason, string NextStep, string Status, Guid? OwnerId, DateTimeOffset? SnoozeUntil,
    int SignalCount, bool Conflict, DateTimeOffset UpdatedAt, int Revision, string? TimeZone, bool ByAi, string? Progress,
    IReadOnlyList<SignalView>? Signals = null, IReadOnlyList<DecisionView>? History = null)
{
    public static OpportunityView Of(Opportunity o, string? progress) =>
        new(o.Id, o.ProductId, o.Kind, o.Title, o.Text, o.Url, o.Deadline, o.Score, o.Recommendation, o.Reason, o.NextStep,
            o.Status, o.OwnerId, o.SnoozeUntil, o.SignalCount, o.Conflict, o.UpdatedAt, o.Revision, o.TimeZone,
            o.Fit != null, progress);
}
