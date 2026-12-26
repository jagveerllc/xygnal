using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Application.Ai;
using Xygnal.Application.Discovery;
using Xygnal.Application.Research;

namespace Xygnal.Tests.Ai;

/// <summary>What <c>Ai:*</c> says in a test.</summary>
public sealed record TestAi(AiOptions Options, AiLimits Limits)
{
    public static TestAi Off => new(new(), new());

    public static TestAi Settings(int dailyRequests = 1) => new(
        new() { Provider = AiProvider.Vertex, ProjectId = "example-project", Model = "gemini-test" },
        new()
        {
            ProviderLimitsVerified = true, DailyRequests = dailyRequests, MaxTokens = 4096, QueriesPerRequest = 3, QueryPriceUsd = 0.035m,
            TokenPricePerMillionUsd = 2
        });

    /// <summary>Three models at different prices, Helium first.</summary>
    public static TestAi Priced(int dailyRequests = 1)
    {
        var ai = Settings(dailyRequests);
        ai.Options.Model = "gemini-helium";
        ai.Options.Models =
        [
            new() { Id = "gemini-helium", Name = "Gemini Helium", OutputMultiplier = 5, CachedInputMultiplier = 0.05m },
            new() { Id = "gemini-4-neon", UsageMultiplier = 2, OutputMultiplier = 10, CachedInputMultiplier = 0.1m },
            new() { Id = "gemini-4-carbon", UsageMultiplier = 2.6667m, OutputMultiplier = 13.3334m, CachedInputMultiplier = 0.1334m },
        ];
        return ai;
    }

    public AiModels Models => new(Microsoft.Extensions.Options.Options.Create(Options));

    public AiSettings Public => Limits.Describe(Models, Options);

    public void AddTo(IServiceCollection services)
    {
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(Limits));
        services.AddSingleton(Models);
    }
}

/// <summary>Answers every question the same way, or as told.</summary>
public sealed class FakeResearch : IWebResearch
{
    public static readonly AiResult<GroundedAnswer> Answered = new(new GroundedAnswer("A private answer", true,
        [new Citation("Citation", "https://example.org/secret")], "<p>Suggestions</p>"), new(100, 0, 23), 2);

    public AiResult<GroundedAnswer> Result { get; set; } = Answered;

    /// <summary>What happens instead of an answer.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Runs while the question is with Google.</summary>
    public Func<Task>? Meanwhile { get; set; }

    public int Calls { get; private set; }
    public string? Model { get; private set; }
    public bool IsAvailable { get; set; } = true;

    public async Task<AiResult<GroundedAnswer>> QueryAsync(string question, AiModel model, CancellationToken ct)
    {
        Calls++;
        Model = model.Id;
        if (Meanwhile != null) await Meanwhile();
        ct.ThrowIfCancellationRequested();
        return Failure == null ? Result : throw Failure;
    }
}

/// <summary>Writes what it is told, and remembers what it was given.</summary>
public sealed class FakeModel : IAiClient
{
    public Dictionary<string, string> Text { get; set; } = [];
    public AiRequest? Asked { get; private set; }

    public Task<AiAnswer> AskAsync(AiRequest request, CancellationToken ct)
    {
        Asked = request;
        var fields = request.Schema.GetProperty("required").EnumerateArray().Select(field => field.GetString()!);
        return Task.FromResult(new AiAnswer(JsonSerializer.SerializeToElement(fields.ToDictionary(f => f, f => Text.GetValueOrDefault(f, ""))), new(1000, 0, 100)));
    }
}

/// <summary>Knows one page.</summary>
public sealed class FakePages : IPageReader
{
    public WebPage? Page { get; set; }
    public string? Url { get; private set; }

    public Task<WebPage?> ReadAsync(string url, CancellationToken ct)
    {
        Url = url;
        return Task.FromResult(Page);
    }
}
