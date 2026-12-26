using Xygnal.Application.Ai;

namespace Xygnal.Application.Research;

/// <summary>A model that answers one question from the web, with its sources.</summary>
public interface IWebResearch
{
    /// <summary>Whether the configured provider can search.</summary>
    bool IsAvailable { get; }

    /// <summary>Fails the way <see cref="IAiClient"/> does.</summary>
    Task<AiResult<GroundedAnswer>> QueryAsync(string question, AiModel model, CancellationToken ct);
}
