namespace Xygnal.Domain.Ai;

/// <summary>That someone asked the AI model for something, for the daily limit. Never store what was asked or answered.</summary>
public sealed class AiRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public DateTimeOffset At { get; set; }
}
