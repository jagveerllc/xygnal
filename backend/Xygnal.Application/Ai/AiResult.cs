namespace Xygnal.Application.Ai;

/// <summary>What came back for one request, and what it took.</summary>
/// <param name="Usage">Null when the provider didn't say.</param>
/// <param name="Searches">Searches that were run.</param>
public sealed record AiResult<T>(T Result, AiUsage? Usage, int Searches = 0);
