using System.Text.Json;
using Microsoft.Extensions.Options;
using Xygnal.Application.Ai;
using Xygnal.Application.Research;

namespace Xygnal.Infrastructure.Research;

/// <summary>Gemini with the Google Search tool.</summary>
public sealed class GoogleResearch(AiConnection google, IOptions<AiLimits> limits) : IWebResearch
{
    /// <summary>
    /// How long the first try may take. Google answers most questions within 30 seconds, but now and then a call stays
    /// silent for minutes, while asking again works at once.
    /// </summary>
    internal TimeSpan FirstTry { get; init; } = TimeSpan.FromSeconds(60);

    public bool IsAvailable => google.IsGoogle;

    public async Task<AiResult<GroundedAnswer>> QueryAsync(string question, AiModel model, CancellationToken ct)
    {
        try { return await AskAsync(question, model, FirstTry, ct); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        return await AskAsync(question, model, AiRequests.Longest - FirstTry, ct);
    }

    private async Task<AiResult<GroundedAnswer>> AskAsync(string question, AiModel model, TimeSpan patience, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(patience);
        return Parse(await google.SendAsync(model, new
        {
            systemInstruction = new { parts = new[] { new { text = Instruction(limits.Value.QueriesPerRequest) } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = question } } } },
            tools = new[] { new { googleSearch = new { } } },
            generationConfig = new
            {
                candidateCount = 1, maxOutputTokens = limits.Value.MaxTokens - AiLimits.InputAllowance,
                thinkingConfig = model.ThinkingLevel is { } level ? new { thinkingLevel = level.ToString().ToUpperInvariant() } : null
            }
        }, limit.Token));
    }

    // Without it a question ran up to 20 searches and took up to two minutes. The grounding tool has no setting for this.
    internal static string Instruction(int queriesPerRequest) =>
        $"Answer from a few well-chosen web searches: run at most {Math.Min(AiLimits.RequestedSearches, queriesPerRequest)} " +
        "in total. Keep the answer under 400 words.";

    /// <summary>Reads the answer, or says that there is none to show: it is missing, cut off or against Google's terms.</summary>
    internal static AiResult<GroundedAnswer> Parse(JsonElement root)
    {
        var usage = AiUsage.Read(AiProvider.Vertex, root);
        if (!root.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
            throw new AiAnswerException("Google gave no answer.", usage,
                declined: root.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out _));
        var candidate = candidates[0];
        var answer = candidate.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts)
            ? string.Concat(parts.EnumerateArray().Where(p => !p.TryGetProperty("thought", out var thought) || !thought.GetBoolean())
                .Select(p => p.TryGetProperty("text", out var text) ? text.GetString() : null))
            : "";
        var cutOff = candidate.TryGetProperty("finishReason", out var reason) && reason.GetString() == "MAX_TOKENS";
        var citations = new List<Citation>();
        string? suggestions = null;
        var queries = 0;
        var sources = 0;
        if (candidate.TryGetProperty("groundingMetadata", out var metadata))
        {
            if (metadata.TryGetProperty("webSearchQueries", out var searches)) queries = searches.GetArrayLength();
            if (metadata.TryGetProperty("searchEntryPoint", out var entry) && entry.TryGetProperty("renderedContent", out var html))
                suggestions = html.GetString();
            if (metadata.TryGetProperty("groundingChunks", out var chunks))
            {
                sources = chunks.GetArrayLength();
                foreach (var c in chunks.EnumerateArray())
                {
                    if (!c.TryGetProperty("web", out var web) || !web.TryGetProperty("uri", out var address)) continue;
                    var link = address.GetString();
                    // Leave out a link that isn't safe to follow. The rest of the answer stands.
                    if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) ||
                        uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo)) continue;
                    citations.Add(new(web.TryGetProperty("title", out var t) ? t.GetString() ?? uri.Host : uri.Host, link!));
                }
            }
        }
        // Sources without the list of searches still took one. Google's terms require its suggestions next to a grounded answer.
        if (sources > 0) queries = Math.Max(queries, 1);
        if (string.IsNullOrWhiteSpace(answer) || cutOff || queries > 0 && string.IsNullOrWhiteSpace(suggestions))
            throw new AiAnswerException("Google's answer can't be shown.", usage);
        return new(new(answer, queries > 0 && citations.Count > 0, [.. citations], suggestions), usage, queries);
    }
}
