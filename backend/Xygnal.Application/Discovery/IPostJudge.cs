using Xygnal.Application.Ai;

namespace Xygnal.Application.Discovery;

/// <summary>An AI model that finds the posts worth a product maker's time.</summary>
public interface IPostJudge
{
    /// <summary>Fails the way <see cref="IAiClient"/> does, but not for an answer that can't be used.</summary>
    Task<Judgement> JudgeAsync(Product product, IReadOnlyList<Decision> earlier, IReadOnlyList<Post> posts, AiModel model, CancellationToken ct);
}

public sealed record Post(string Title, string Text);

/// <summary>What the people of the workspace made of an earlier post for the product.</summary>
public sealed record Decision(string Title, bool Kept);

/// <summary>A post that is worth it: 3 when its author asks for the product, 2 when it is a place to join in.</summary>
public sealed record Lead(int Fit, string Reason);

/// <param name="Leads">By their place in the list of posts. The others are none. Null when the answer can't be used.</param>
public sealed record Judgement(IReadOnlyDictionary<int, Lead>? Leads, AiUsage? Usage);
