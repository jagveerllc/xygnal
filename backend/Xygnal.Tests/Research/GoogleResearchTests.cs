using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jagveer.Platform.Runtime.Ai;
using Microsoft.Extensions.Options;
using Xygnal.Application.Ai;
using Xygnal.Application.Research;
using Xygnal.Infrastructure.Research;
using Xygnal.Tests.Ai;

namespace Xygnal.Tests.Research;

public sealed class GoogleResearchTests
{
    private static ValidateOptionsResult Validate(TestAi ai) => new AiLimitsValidator(ai.Models, Options.Create(ai.Options)).Validate(null, ai.Limits);

    [Fact]
    public void Research_that_is_on_needs_every_limit()
    {
        Assert.True(Validate(TestAi.Off).Succeeded);
        Assert.True(Validate(TestAi.Settings()).Succeeded);
        foreach (var change in new Action<AiLimits>[]
        {
            o => o.ProviderLimitsVerified = false, o => o.DailyRequests = 0, o => o.QueriesPerRequest = 101, o => o.MaxTokens = 100,
            o => o.QueryPriceUsd = 0, o => o.TokenPricePerMillionUsd = 0, o => o.DailyPosts = 0
        })
        {
            var ai = TestAi.Settings();
            change(ai.Limits);
            Assert.Single(Validate(ai).Failures!);
        }
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public void A_provider_that_cant_search_needs_no_limits_for_searches(AiProvider provider)
    {
        var ai = TestAi.Settings();
        ai.Options.Provider = provider;
        (ai.Limits.QueriesPerRequest, ai.Limits.QueryPriceUsd) = (0, 0);
        Assert.True(Validate(ai).Succeeded);
        ai.Limits.DailyRequests = 0;
        Assert.Single(Validate(ai).Failures!);
    }

    private sealed class SignedIn : IGoogleAccess
    {
        public Task<string> GetTokenAsync(CancellationToken ct) => Task.FromResult("fixture");
    }

    private sealed class SilentThenAnswers : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string? Thinking { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (++Calls == 1) await Task.Delay(Timeout.Infinite, ct);
            var json = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Thinking = json.GetProperty("generationConfig").GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString();
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    candidates = new[] { new { content = new { parts = new[] { new { text = "answer" } } } } },
                    usageMetadata = new { promptTokenCount = 10, candidatesTokenCount = 5, totalTokenCount = 15 }
                })
            };
        }
    }

    [Fact]
    public async Task A_silent_call_is_tried_once_more()
    {
        using var remote = new SilentThenAnswers();
        using var http = new HttpClient(remote);
        var ai = TestAi.Settings();
        var web = new GoogleResearch(new(http, Options.Create(ai.Options), new SignedIn()), Options.Create(ai.Limits)) { FirstTry = TimeSpan.FromMilliseconds(50) };
        Assert.Equal("answer", (await web.QueryAsync("Question", ai.Models.Default with { ThinkingLevel = AiThinkingLevel.Low }, default)).Result.Answer);
        Assert.Equal(2, remote.Calls);
        Assert.Equal("LOW", remote.Thinking);
    }

    [Fact]
    public void Grounding_requires_intact_suggestions_and_citations()
    {
        var parts = new[] { new { text = "answer" } };
        AiResult<GroundedAnswer> Parse(object groundingMetadata) => GoogleResearch.Parse(JsonSerializer.SerializeToElement(new
        {
            candidates = new[] { new { content = new { parts }, groundingMetadata } },
            usageMetadata = new { totalTokenCount = 152 }
        }));
        static (long, bool) Refuse(object answer)
        {
            var useless = Assert.Throws<AiAnswerException>(() => GoogleResearch.Parse(JsonSerializer.SerializeToElement(answer)));
            return (useless.Usage!.Output, useless.Declined);
        }
        Assert.False(Parse(new { }).Result.Grounded);
        Assert.Equal((152, false), Refuse(new
        {
            candidates = new[] { new { content = new { parts }, finishReason = "MAX_TOKENS" } }, usageMetadata = new { totalTokenCount = 152 }
        }));
        Assert.Equal((10, true), Refuse(new { promptFeedback = new { blockReason = "SAFETY" }, usageMetadata = new { totalTokenCount = 10 } }));
        var webSearchQueries = new[] { "one", "two" };
        var searchEntryPoint = new { renderedContent = "<p>search</p>" };
        Assert.Throws<AiAnswerException>(() => Parse(new { webSearchQueries }));
        Assert.False(Parse(new { webSearchQueries, searchEntryPoint }).Result.Grounded);
        var response = Parse(new
        {
            webSearchQueries, searchEntryPoint,
            groundingChunks = new[] { new { web = new { uri = "https://example.org/research?q=1", title = "Paper" } } }
        });
        Assert.Equal(2, response.Searches);
        Assert.True(response.Result.Grounded);
        Assert.Equal("https://example.org/research?q=1", Assert.Single(response.Result.Citations).Url);
        Assert.Equal(searchEntryPoint.renderedContent, response.Result.SuggestionsHtml);
        // Sources without a list of searches still took a search. A link that isn't safe to follow is left out.
        response = Parse(new
        {
            searchEntryPoint,
            groundingChunks = new[]
            {
                new { web = new { uri = "http://example.org/", title = "Plain" } },
                new { web = new { uri = "https://user@example.org/", title = "Credentials" } },
                new { web = new { uri = "https://example.org/", title = "Paper" } }
            }
        });
        Assert.Equal(1, response.Searches);
        Assert.Equal("Paper", Assert.Single(response.Result.Citations).Title);
    }

    [Fact]
    public void A_question_holds_the_most_it_can_take()
    {
        Assert.Equal(4096, TestAi.Settings().Limits.ReserveQuestion(TestAi.Settings().Models.Default));
        var ai = TestAi.Priced();
        ai.Limits.MaxTokens = 16384;
        Assert.Equal(3000 + 13384 * 5, ai.Limits.ReserveQuestion(ai.Models.Default));
        Assert.Equal(186455, ai.Limits.ReserveQuestion(ai.Models.Choose("gemini-4-carbon"))); // no cache discount before the call
    }
}
