using Microsoft.Extensions.Options;

namespace Xygnal.Application.Ai;

/// <summary>
/// <c>Ai</c>, next to the shared settings of the model: how much the app asks for web research, drafts and matching posts, and
/// what the operator's prices are.
/// </summary>
public sealed class AiLimits
{
    public const int QuestionLength = 600;

    /// <summary>The most searches the model is asked to run. It is a request, so more are still reserved.</summary>
    public const int RequestedSearches = 8;

    /// <summary>What a question holds for its input.</summary>
    public const int InputAllowance = 3000;

    /// <summary>
    /// The most tokens that what a draft is given may take, and what it writes, thinking included. Measured: up to 220 for the
    /// text, and 1,600 more for the thinking of Gemini 4 Neon.
    /// </summary>
    public const int DraftInput = 6000, DraftOutput = 4096;

    /// <summary>
    /// The operator has set a quota in the Google Cloud project. One answer may run several searches, and Google has no
    /// setting that limits them per request.
    /// </summary>
    public bool ProviderLimitsVerified { get; set; }

    /// <summary>Questions and drafts a workspace may ask for in a day, also those that end without an answer and cost nothing.</summary>
    public int DailyRequests { get; set; }
    public int QueriesPerRequest { get; set; }

    /// <summary>Whether the default model also matches new posts from feeds, pages and the directory.</summary>
    public bool MatchPosts { get; set; }

    /// <summary>Posts that a workspace may have matched in a day, also those in answers that failed and cost nothing.</summary>
    public int DailyPosts { get; set; } = 1000;
    public int MaxTokens { get; set; } = 4096;
    public decimal TokenPricePerMillionUsd { get; set; }
    public decimal QueryPriceUsd { get; set; }

    /// <summary>What a thousand posts of ordinary length took when it was measured.</summary>
    private static readonly AiUsage ThousandPosts = new(170_000, 0, 9_000);

    /// <summary>What the web page shows: the models on offer and the most a question or a draft can cost, or none while AI is off.</summary>
    public AiSettings Describe(AiModels models, AiOptions options) => new(
        NameOf(options),
        [.. models.Offered.Select(m => new ModelChoice(m.Id, m.Name, m.UsageMultiplier, m.Default,
            QueryPriceUsd * QueriesPerRequest + CostUsd(ReserveQuestion(m)), CostUsd(ReserveDraft(m))))],
        models.Enabled && MatchPosts ? new(DailyPosts, Math.Round(CostUsd(models.Default.Weigh(ThousandPosts)!.Value), 2)) : null);

    /// <summary>The most units a question can take. Its searches are held apart.</summary>
    public long ReserveQuestion(AiModel model) => model.Reserve(InputAllowance, MaxTokens - InputAllowance);

    public static long ReserveDraft(AiModel model) => model.Reserve(DraftInput, DraftOutput);

    private static string? NameOf(AiOptions options) => options.Provider switch
    {
        AiProvider.Gemini or AiProvider.Vertex => "Google Gemini",
        AiProvider.Anthropic => "Anthropic",
        // Many servers speak OpenAI's format.
        AiProvider.OpenAI when Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var url) && url.Host == "api.openai.com" => "OpenAI",
        _ => null
    };

    private decimal CostUsd(long units) => TokenPricePerMillionUsd * units / 1_000_000;
}

/// <summary><c>settings.ai</c> of <c>GET /api/config</c>, which anyone can read.</summary>
/// <param name="Provider">Who gets what people send to the model. Null: it is off, or a server of the operator's choice.</param>
/// <param name="Matching">Null: posts are matched by words only.</param>
public sealed record AiSettings(string? Provider, IReadOnlyList<ModelChoice> Models, MatchingSettings? Matching);

/// <param name="ThousandPostsUsd">About what the workspace's usage pays for a thousand posts.</param>
public sealed record MatchingSettings(int DailyPosts, decimal ThousandPostsUsd);

public sealed record ModelChoice(string Id, string Name, decimal UsageMultiplier, bool Default, decimal MaxCostUsd,
    decimal DraftCostUsd);

/// <summary>Fails startup when AI is on and a limit is missing or wrong.</summary>
public sealed class AiLimitsValidator(AiModels models, IOptions<AiOptions> ai) : IValidateOptions<AiLimits>
{
    public ValidateOptionsResult Validate(string? name, AiLimits options)
    {
        if (!models.Enabled) return ValidateOptionsResult.Success;
        var failures = new List<string>();
        // Only Google's models search the web, so with another provider there is nothing to say about searches.
        var searches = ai.Value.Provider is AiProvider.Gemini or AiProvider.Vertex;
        Require(options.ProviderLimitsVerified, "ProviderLimitsVerified must be true: set a quota for the model at its provider first.");
        Require(options.DailyRequests is > 0 and <= 1000, "DailyRequests must be 1 to 1,000.");
        Require(!searches || options.QueriesPerRequest is > 0 and <= 100, "QueriesPerRequest must be 1 to 100.");
        Require(options.DailyPosts is > 0 and <= 100_000, "DailyPosts must be 1 to 100,000.");
        Require(options.MaxTokens is >= 4096 and <= 32768, "MaxTokens must be 4,096 to 32,768.");
        Require(options.TokenPricePerMillionUsd > 0, "TokenPricePerMillionUsd must be above 0.");
        Require(!searches || options.QueryPriceUsd > 0, "QueryPriceUsd must be above 0.");
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);

        void Require(bool valid, string message)
        {
            if (!valid) failures.Add("Ai:" + message);
        }
    }
}
