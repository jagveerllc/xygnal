using Xygnal.Application.Discovery;
using Xygnal.Domain.Discovery;

namespace Xygnal.Tests.Discovery;

public sealed class RankingTests
{
    private static readonly DateTimeOffset Now = new FakeClock().Value;

    private static Opportunity Rank(string text, string audience = "", string exclusions = "", DateTimeOffset? published = null)
    {
        var source = new Source { Kind = "feed" };
        var item = new Opportunity();
        var signal = new Signal { SourceId = source.Id, Title = text, ObservedAt = Now, PublishedAt = published };
        Ranking.Apply(item, new Product { Name = "Kestrel", Audience = audience, Exclusions = exclusions }, [signal],
            new Dictionary<Guid, Source> { [source.Id] = source }, Now);
        return item;
    }

    [Theory]
    [InlineData("AI", "Email us about our training weekend for teachers", false)]
    [InlineData("art", "Teachers start their first browser game", false)]
    [InlineData("AI", "An AI course for teachers", true)]
    [InlineData("job board, press release", "Teachers: a new job board", true)]
    [InlineData("job boards", "Teachers: a new job board", true)]
    [InlineData("job board", "A board of teachers with a job", false)]
    [InlineData("C++", "Teachers of C++ meet", true)]
    [InlineData(" , !", "Teachers meet", false)]
    public void ExclusionsMatchWholeWordsAndPhrases(string exclusions, string text, bool excluded) =>
        Assert.Equal(excluded, Rank(text, "Teachers", exclusions).Reason.StartsWith("Excluded"));

    [Theory]
    [InlineData("Game jams", "Is there a jam this weekend?")]
    [InlineData("Devs", "Where does one dev start?")]
    [InlineData("Web agencies", "How should an agency check its sites?", false)]
    [InlineData("Sending invoices", "How do you all do invoicing?")]
    [InlineData("Podcasters", "Where do I put my podcast?")]
    [InlineData("Postgres users", "PostgreSQL or something else?")]
    [InlineData("Conductors", "Is a semiconductor a metal?", false)]
    public void OtherFormsOfAWordMatch(string audience, string text, bool matches = true) =>
        Assert.Equal(matches ? "investigate" : "archive", Rank(text, audience).Recommendation);

    [Theory]
    [InlineData("Choirs need sheet music to share", "investigate")] // one subject, with an everyday word beside it
    [InlineData("Choirs met today", "archive")] // one subject, and nobody asks for anything
    [InlineData("Which choirs met today?", "investigate")]
    [InlineData("Who can share the list?", "archive")] // everyday words only
    [InlineData("How do choirs run a rehearsal?", "act")] // two subjects and a question
    [InlineData("A choir at rehearsal", "investigate")]
    [InlineData("What is Kestrel?", "investigate")]
    public void ASubjectHasToMatch(string text, string recommendation) =>
        Assert.Equal(recommendation, Rank(text, "Choirs that share a rehearsal list").Recommendation);

    [Theory]
    [InlineData("New products", "News of the day")]
    [InlineData("Glas", "A glass house")]
    public void AnSThatIsNoPluralStays(string audience, string text) => Assert.Equal("archive", Rank(text, audience).Recommendation);

    [Fact]
    public void EvidenceCountsForLessAfterNinetyDays()
    {
        var fresh = Rank("Teachers looking for simulations", "Teachers, simulations", published: Now.AddDays(-89));
        var old = Rank("Teachers looking for simulations", "Teachers, simulations", published: Now.AddDays(-90));
        Assert.Equal(Now.AddDays(1), fresh.StaleAt);
        Assert.Null(old.StaleAt);
        Assert.Equal(30, fresh.Score - old.Score);
        Assert.Equal("investigate", old.Recommendation);
    }
}
