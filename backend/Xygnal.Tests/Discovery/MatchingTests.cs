using System.Text.Json;
using Xunit.Abstractions;
using Xygnal.Application.Discovery;
using Xygnal.Domain.Discovery;

namespace Xygnal.Tests.Discovery;

/// <summary>
/// Measures matching on 200 invented posts for ten invented products (Fixtures/matching.json): people who ask for what
/// the product does, posts that its audience would read, and posts that only share words with the profile. Change the
/// rules with the five products marked "tune" and look at the five marked "check" only afterwards.
/// </summary>
public sealed class MatchingTests(ITestOutputHelper output)
{
    private sealed record Case(string Set, string Name, string Audience, string Problem, string[] Asks, string[] Fits, string[] Other);

    private static readonly DateTimeOffset Now = new FakeClock().Value;

    private static readonly Case[] Cases = JsonSerializer.Deserialize<Case[]>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Discovery", "Fixtures", "matching.json")), JsonSerializerOptions.Web)!;

    private static Opportunity Rank(Case product, string text)
    {
        var source = new Source { Kind = "feed" };
        var item = new Opportunity();
        Ranking.Apply(item, new Product { Name = product.Name, Audience = product.Audience, Problem = product.Problem },
            [new Signal { SourceId = source.Id, Title = text, ObservedAt = Now }],
            new Dictionary<Guid, Source> { [source.Id] = source }, Now);
        return item;
    }

    [Theory]
    [InlineData("tune")]
    [InlineData("check")]
    public void Posts_that_only_share_words_stay_out(string set)
    {
        var posts = Cases.Where(c => c.Set == set).SelectMany(c =>
            c.Asks.Select(text => (Kind: "ask", text)).Concat(c.Fits.Select(text => (Kind: "fit", text)))
                .Concat(c.Other.Select(text => (Kind: "other", text)))
                .Select(post => (c.Name, post.Kind, Text: post.text, Item: Rank(c, post.text)))).ToArray();
        foreach (var post in posts.OrderBy(p => p.Name).ThenBy(p => p.Kind).ThenByDescending(p => p.Item.Score))
            output.WriteLine($"{post.Kind,-5} {post.Item.Recommendation,-11} {post.Item.Score,3} {post.Text} | {post.Item.Reason}");
        int Count(string kind, Func<Opportunity, bool> test) => posts.Count(p => p.Kind == kind && test(p.Item));
        foreach (var kind in new[] { "ask", "fit", "other" })
            output.WriteLine($"{set} {kind}: {Count(kind, o => o.Recommendation == "act")} act, " +
                $"{Count(kind, o => o.Recommendation == "investigate")} investigate, {Count(kind, o => o.Score == 0)} hidden");
        Assert.True(Count("other", o => o.Score > 0) <= 10, "Too many posts that only share words are shown.");
        Assert.True(Count("ask", o => o.Score > 0) >= 14, "Too many people who ask for the product are missed.");
        Assert.Equal(0, Count("other", o => o.Recommendation == "act"));
    }
}
