using Microsoft.Extensions.DependencyInjection;
using Xygnal.Application.Actions;
using Xygnal.Application.Discovery;
using Xygnal.Application.Products;

namespace Xygnal.Tests.Ai;

/// <summary>Texts that the AI model writes for a person to edit: messages about an opportunity, and a product's profile.</summary>
public sealed class DraftTests : IDisposable
{
    private readonly XygnalDbContext db = TestDb.Create();
    private readonly Actor actor = TestDb.Owner();
    private readonly FakeUsage usage = new();
    private readonly FakeModel writer = new();
    private readonly FakePages pages = new();
    private readonly XygnalHandlers app;
    private readonly Product product;

    public DraftTests()
    {
        app = new(db, new TestAuthority(actor), new FakeClock(), services =>
        {
            TestAi.Priced(dailyRequests: 5).AddTo(services);
            services.AddSingleton<IUsageMeter>(usage);
            services.AddSingleton<IAiClient>(writer);
            services.AddSingleton<IPageReader>(pages);
        });
        product = new() { WorkspaceId = actor.WorkspaceId, Name = "Billsy", Audience = "Freelancers", Problem = "Writing invoices", Kit = "Built by two former bookkeepers" };
        db.Workspaces.Add(new() { Id = actor.WorkspaceId, ExternalId = actor.ExternalId });
        db.Products.Add(product);
        db.SaveChanges();
        writer.Text = new() { ["text"] = " I made Billsy, and [your name] can\0 help." };
    }

    public void Dispose()
    {
        app.Dispose();
        db.Dispose();
    }

    private async Task<Guid> MatchAsync(string? kind = null, string source = "manual")
    {
        var from = db.Sources.Add(new() { WorkspaceId = actor.WorkspaceId, ProductId = product.Id, Key = source, Kind = source, Name = source }).Entity;
        await db.SaveChangesAsync();
        await app.Service<Ingestion>().IngestAsync(product, from, [new($"Who writes your invoices? {kind}", "I lose an evening a month.", Kind: kind)], [], false, default);
        await db.SaveChangesAsync();
        return (await db.Opportunities.SingleAsync()).Id;
    }

    [Theory]
    [InlineData(null, "reply to its author")]
    [InlineData("event", "proposal for a talk")]
    [InlineData("podcast", "email to its hosts")]
    public async Task A_draft_fits_the_kind_of_match_and_is_paid_from_usage(string? kind, string form)
    {
        var draft = await app.Send(new DraftMessageCommand(actor, await MatchAsync(kind), "Mention our free plan", null));
        Assert.Equal("I made Billsy, and [your name] can help.", draft.Text);
        Assert.Contains(form, writer.Asked!.Instruction);
        foreach (var fact in new[] { "Billsy", "former bookkeepers", "Who writes your invoices?", "an evening a month", "our free plan" })
            Assert.Contains(fact, writer.Asked!.Prompt);
        // 1,000 tokens in and 100 out, which cost five times as much. The most it can take is held.
        Assert.Equal(["ai_tokens 1500"], usage.Settled);
        Assert.Equal(26_480, usage.Reserved["ai_tokens"]);
        Assert.Empty(db.WorkItems);
    }

    [Fact]
    public async Task An_empty_draft_is_free()
    {
        writer.Text = [];
        Assert.Equal(422, await app.Refused(new DraftMessageCommand(actor, await MatchAsync(), null, null)));
        Assert.Equal(["ai_tokens released"], usage.Settled);
        Assert.Single(db.AiRequests);
    }

    [Fact]
    public async Task What_customers_said_and_other_peoples_matches_stay_here()
    {
        var match = await MatchAsync(source: "feedback");
        Assert.Equal(409, await app.Refused(new DraftMessageCommand(actor, match, null, null)));
        Assert.Equal(404, await app.Refused(new DraftMessageCommand(TestDb.Owner(), match, null, null)));
        actor.Role = "Viewer";
        Assert.Equal(403, await app.Refused(new DraftMessageCommand(actor, match, null, null)));
        Assert.Null(writer.Asked);
        Assert.Empty(db.AiRequests);
    }

    [Fact]
    public async Task A_website_becomes_a_profile_to_check()
    {
        pages.Page = new("Billsy", "Invoices for freelancers who would rather do their work.", "Start free");
        writer.Text = new() { ["name"] = "Billsy", ["audience"] = "Freelancers\n", ["problem"] = "Getting paid <b>late</b>", ["goal"] = "Send a first invoice" };
        Assert.Equal(new("Billsy", "Freelancers", "Getting paid late", "Send a first invoice"), await app.Send(new DraftProfileCommand(actor, "https://billsy.example.org", null)));
        Assert.Equal("https://billsy.example.org/", pages.Url);
        Assert.Contains("rather do their work", writer.Asked!.Prompt);
        Assert.Single(db.Products);
    }

    [Theory]
    [InlineData("http://billsy.example.org", 400)]
    [InlineData("https://10.0.0.1/", 400)]
    [InlineData("https://empty.example.org/", 422)]
    public async Task A_website_without_text_asks_nobody(string url, int status)
    {
        pages.Page = url.Contains("empty") ? new("App", "", "Loading…") : null;
        Assert.Equal(status, await app.Refused(new DraftProfileCommand(actor, url, null)));
        Assert.Null(writer.Asked);
        Assert.Empty(usage.Settled);
    }

    [Fact]
    public void A_page_is_read_without_its_code()
    {
        var page = SubscriptionParser.ReadPage("""
            <html><head><title>Billsy &amp; friends</title><meta content='Invoices "done"' property="og:description"><style>b{}</style></head>
            <body><script>alert("no")</script><h1>Get paid</h1><p>on time</p></body></html>
            """);
        Assert.Equal(new("Billsy & friends", "Invoices \"done\"", "Billsy & friends Get paid on time"), page);
        Assert.Throws<InvalidDataException>(() => SubscriptionParser.ReadPage("<script>only()</script>"));
    }

    /// <summary>What is left open never ends. The largest page of it is read as fast as any other.</summary>
    [Theory]
    [InlineData("<title<b>")]
    [InlineData("<title>")]
    [InlineData("<script>")]
    [InlineData("<svg><b>")]
    [InlineData("<meta name=")]
    [InlineData("<!--")]
    [InlineData("<")]
    [InlineData(" ")]
    public async Task A_page_that_closes_nothing_is_read_in_no_time(string open)
    {
        var body = "<title>Billsy</title>Get paid" + string.Concat(Enumerable.Repeat(open, (CsvFile.MaxBytes - 40) / open.Length)) + "</title>";
        var page = await Task.Run(() => SubscriptionParser.ReadPage(body)).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Billsy", page.Title);
        Assert.StartsWith("Billsy Get paid", page.Text);
    }
}
