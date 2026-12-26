namespace Xygnal.Domain.Ai;

/// <summary>Posts submitted to matching on a UTC day. A product or opportunity can change without erasing this total.</summary>
public sealed class PostJudgementDay
{
    public Guid WorkspaceId { get; set; }
    public DateOnly Day { get; set; }
    public int Count { get; set; }
}
