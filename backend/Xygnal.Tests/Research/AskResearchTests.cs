using System.Net;
using System.Text.Json;
using Jagveer.Platform.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Application.Research;
using Xygnal.Tests.Ai;

namespace Xygnal.Tests.Research;

public sealed class AskResearchTests : IDisposable
{
    private readonly XygnalDbContext db = TestDb.Create();
    private readonly Actor actor = TestDb.Owner();
    private readonly FakeResearch google = new();
    private readonly FakeUsage usage = new();
    private readonly TestAccounts accounts = new();
    private readonly List<XygnalHandlers> apps = [];

    public void Dispose()
    {
        apps.ForEach(app => app.Dispose());
        db.Dispose();
    }

    private XygnalHandlers App(TestAi? ai = null, Dictionary<string, string?>? settings = null)
    {
        var app = new XygnalHandlers(db, configure: services =>
        {
            (ai ?? TestAi.Settings()).AddTo(services);
            services.AddSingleton<IWebResearch>(google);
            services.AddSingleton<IUsageMeter>(usage);
            services.AddHttpClient("accounts").ConfigurePrimaryHttpMessageHandler(() => accounts);
        }, settings: settings);
        apps.Add(app);
        return app;
    }

    private async Task<AskResearchCommand> QuestionAsync(Actor? asker = null, string? model = null)
    {
        asker ??= actor;
        var product = new Product { WorkspaceId = asker.WorkspaceId };
        db.Add(product);
        await db.SaveChangesAsync();
        return new(asker, product.Id, "A sensitive question", model);
    }

    [Fact]
    public async Task Only_usage_counts_survive_the_private_request()
    {
        var app = App();
        var question = await QuestionAsync();
        Assert.True((await app.Send(question)).Grounded);
        db.ChangeTracker.Clear();
        var record = await db.AiRequests.SingleAsync();
        Assert.Equal(["ai_tokens 123", "grounding_queries 2"], usage.Settled.Order());
        var json = JsonSerializer.Serialize(record);
        foreach (var value in new[] { "sensitive", "private", "Suggestions", "example.org", "Citation" })
            Assert.DoesNotContain(value, json);
        Assert.False((await app.Send(new GetResearchQuery(actor))).Enabled);
        Assert.True((await app.Send(new GetResearchQuery(TestDb.Owner()))).Enabled);
        Assert.Equal(429, await app.Refused(question));
        Assert.Equal(1, google.Calls);
    }

    [Fact]
    public async Task Research_that_is_sold_separately_waits_for_the_purchase()
    {
        var app = App(settings: new() { ["Commerce:Resources:Research"] = "field-research" });
        var question = await QuestionAsync();
        accounts.Purchased = false;
        Assert.Equal(402, await app.Refused(question));
        var access = await app.Send(new GetResearchQuery(actor));
        Assert.Equal((false, false, "https://account.example.org/marketplace?product=xygnal&resource=field-research"),
            (access.Enabled, access.Upgrade, access.Offer));
        accounts.Purchased = null;
        Assert.Equal(503, await app.Refused(question));
        Assert.False((await app.Send(new GetResearchQuery(actor))).Enabled);
        Assert.Empty(db.AiRequests);
        Assert.Equal(0, google.Calls);
        accounts.Purchased = true;
        Assert.True((await app.Send(question)).Grounded);
    }

    [Fact]
    public async Task Access_and_configuration_are_required_before_contacting_Google()
    {
        var app = App();
        var question = await QuestionAsync();
        actor.IsDelegated = true;
        Assert.Equal(403, await app.Refused(question));
        actor.IsDelegated = false;
        actor.Role = "Viewer";
        Assert.Equal(403, await app.Refused(question));
        actor.Role = "Member";
        actor.SetFeatures("agents");
        Assert.Equal(402, await app.Refused(question));
        var access = await app.Send(new GetResearchQuery(actor));
        Assert.Equal((false, true), (access.Enabled, access.Upgrade));
        actor.SetFeatures("agents", "ai");
        Assert.Equal(404, await app.Refused(question with { Actor = TestDb.Owner() }));
        Assert.Equal(400, await app.Refused(question with { Query = " " }));
        Assert.Equal(400, await app.Refused(question with { Query = new string('q', 601) }));
        Assert.Equal(400, await app.Refused(question with { Model = "gemini-other" }));
        Assert.Equal(404, await App(TestAi.Off).Refused(question));
        google.IsAvailable = false;
        Assert.Equal(404, await app.Refused(question));
        Assert.False((await app.Send(new GetResearchQuery(actor))).Enabled);
        Assert.Empty(db.AiRequests);
        Assert.Equal(0, google.Calls);
    }

    [Fact]
    public async Task A_question_without_an_answer_is_free_but_counts_toward_the_day()
    {
        var app = App(TestAi.Settings(dailyRequests: 10));
        var question = await QuestionAsync();
        google.Failure = new TimeoutException();
        Assert.Equal(503, await app.Refused(question));
        foreach (var declined in new[] { true, false })
        {
            // Google charges for these. The person doesn't pay for them.
            google.Failure = new AiAnswerException("No answer", new(17, 0, 0), declined);
            var error = await Assert.ThrowsAsync<RuleException>(() => app.Send(question));
            Assert.Equal(422, error.Status);
            Assert.Contains("You weren't charged", error.Message);
        }
        Assert.Equal(6, usage.Settled.Count(entry => entry.EndsWith("released", StringComparison.Ordinal)));
        // Nothing is retried by itself.
        Assert.Equal(3, google.Calls);
        Assert.Equal(7, (await app.Send(new GetResearchQuery(actor))).Remaining);
    }

    [Fact]
    public async Task Where_usage_is_unlimited_a_day_has_no_last_question()
    {
        var app = App();
        var question = await QuestionAsync();
        actor.SetLimit(ProductClaim.Usage, null);
        for (var asked = 0; asked < 3; asked++) await app.Send(question);
        Assert.Equal(3, google.Calls);
        var access = await app.Send(new GetResearchQuery(actor));
        Assert.Equal((true, null), (access.Enabled, access.Remaining));
    }

    [Fact]
    public async Task A_refused_request_gives_everything_back()
    {
        var app = App();
        var question = await QuestionAsync();
        google.Failure = new AiRefusedException("Quota", HttpStatusCode.TooManyRequests);
        Assert.Equal(429, await app.Refused(question));
        google.Failure = new AiRefusedException("No such model", HttpStatusCode.NotFound);
        Assert.Equal(503, await app.Refused(question));
        Assert.Empty(await db.AiRequests.ToListAsync());
        Assert.All(usage.Settled, entry => Assert.EndsWith("released", entry));
        google.Failure = null;
        Assert.True((await app.Send(question)).Grounded);
    }

    [Fact]
    public async Task A_workspace_without_usage_left_isnt_searched_for()
    {
        var app = App();
        var question = await QuestionAsync();
        usage.Empty = true;
        await Assert.ThrowsAsync<UsageLimitException>(() => app.Send(question));
        Assert.Equal(0, google.Calls);
        Assert.Empty(await db.AiRequests.ToListAsync());
        Assert.True((await app.Send(new GetResearchQuery(actor))).Enabled);
    }

    [Theory]
    [InlineData(AiProvider.None, null, null)]
    [InlineData(AiProvider.Vertex, null, "Google Gemini")]
    [InlineData(AiProvider.Anthropic, null, "Anthropic")]
    [InlineData(AiProvider.OpenAI, "https://api.openai.com/v1", "OpenAI")]
    [InlineData(AiProvider.OpenAI, "http://models.example.org:8000/v1", null)]
    public void People_read_who_gets_what_they_send(AiProvider provider, string? address, string? name)
    {
        var ai = TestAi.Settings();
        (ai.Options.Provider, ai.Options.BaseUrl) = (provider, address);
        Assert.Equal(name, ai.Public.Provider);
    }

    [Fact]
    public async Task A_chosen_model_holds_its_own_reservation_and_is_charged_its_weighted_units()
    {
        var options = TestAi.Priced(dailyRequests: 10);
        var app = App(options);
        var question = await QuestionAsync();
        var models = options.Public.Models;
        Assert.Equal(["Gemini Helium", "Gemini 4 Neon", "Gemini 4 Carbon"], models.Select(m => m.Name));
        Assert.Equal((true, 1m, 0.105m + 2m * 8480 / 1_000_000), (models[0].Default, models[0].UsageMultiplier, models[0].MaxCostUsd));

        // MaxTokens 4096 holds 8,480 Helium and 16,960 Neon units.
        await app.Send(question);
        Assert.Equal(("gemini-helium", 8480m), (google.Model, usage.Reserved["ai_tokens"]));
        await app.Send(question with { Model = "gemini-4-neon" });
        Assert.Equal(("gemini-4-neon", 16960m), (google.Model, usage.Reserved["ai_tokens"]));
        // 100 input and 23 output tokens: 100 + 23 × 5 on Helium, 100 × 2 + 23 × 10 on Neon.
        Assert.Equal(["ai_tokens 215", "ai_tokens 430"], usage.Settled.Where(entry => entry.StartsWith("ai_tokens")));
    }

    [Fact]
    public async Task Nobody_is_charged_more_than_the_reservation()
    {
        var answer = new GroundedAnswer("answer", false, [], null);
        var app = App(TestAi.Priced(dailyRequests: 2));
        var question = await QuestionAsync();
        // 3,000 input and 1,096 output tokens fill Helium's 8,480 units exactly; one more output token doesn't fit.
        google.Result = new(answer, new(3000, 0, 1096), 0);
        await app.Send(question);
        google.Result = new(answer, new(3000, 0, 1097), 9);
        await app.Send(question);
        Assert.Equal(["ai_tokens 8480", "ai_tokens 8480", "grounding_queries 3", "grounding_queries released"], usage.Settled.Order());
    }

    [Fact]
    public async Task Closing_the_tab_doesnt_interrupt_the_question()
    {
        using var browser = new CancellationTokenSource();
        var app = App();
        google.Meanwhile = browser.CancelAsync;
        google.Result = new(new("answer", false, [], null), new(10, 0, 5), 0);
        await app.Service<ISender>().Send(await QuestionAsync(), browser.Token);
        Assert.Single(db.AiRequests);
        Assert.Equal(["ai_tokens 15", "grounding_queries released"], usage.Settled.Order());
    }

    [PostgresFact]
    public async Task Two_requests_at_once_cant_both_be_the_last_of_the_day()
    {
        await using var postgres = await TestDb.PostgresAsync();
        var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics" };
        await using (var setup = postgres.Open())
        {
            setup.Add(new Xygnal.Domain.Identity.Workspace { Id = actor.WorkspaceId, ExternalId = actor.ExternalId });
            setup.Add(product);
            await setup.SaveChangesAsync();
        }
        var started = new TaskCompletionSource();
        google.Meanwhile = () => started.Task;
        async Task<int> AskAsync()
        {
            await using var context = postgres.Open();
            using var app = new XygnalHandlers(context, configure: services =>
            {
                TestAi.Settings(dailyRequests: 1).AddTo(services);
                services.AddSingleton<IWebResearch>(google);
                services.AddSingleton<IUsageMeter>(new FakeUsage());
            });
            try
            {
                await app.Send(new AskResearchCommand(actor, product.Id, "Question", null));
                return 200;
            }
            catch (RuleException refused)
            {
                started.TrySetResult();
                return refused.Status;
            }
        }
        var results = await Task.WhenAll(AskAsync(), AskAsync()).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal([200, 429], results.Order());
        Assert.Equal(1, google.Calls);
    }
}
