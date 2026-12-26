using System.Globalization;
using System.Text.Json;
using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

/// <summary>A place where a product can be shown or its audience meets.</summary>
/// <param name="Kind">One of <see cref="StarterDirectory.Kinds"/>.</param>
/// <param name="Feed">Its RSS or Atom address, when it has one that a source can read.</param>
public sealed record Venue(string Kind, string Title, string Url, string Text, string? Feed = null)
{
    /// <summary>It as a row of the directory. Its opportunity has the same key in every product.</summary>
    internal Observation Row => new(Title, Text, Url, Kind: Kind);
}

/// <summary>A conference as tech-conferences/conference-data describes it.</summary>
public sealed record Conference(string Name, string Url, DateOnly StartDate, string? City = null, string? Country = null,
    bool Online = false, string? CfpUrl = null, DateOnly? CfpEndDate = null);

/// <summary>The bundled directory (catalog/README.md): venues that we picked, and conferences by topic.</summary>
public static class StarterDirectory
{
    /// <summary>What an opportunity from the directory can be. Everything else is a post.</summary>
    public static readonly string[] Kinds = ["event", "group", "newsletter", "podcast", "launch", "funding"];

    /// <summary>The topics of the conferences, which are also the names of their files, as a reader knows them.</summary>
    public static readonly IReadOnlyDictionary<string, string> Topics = new Dictionary<string, string>
    {
        ["accessibility"] = "accessibility", ["android"] = "Android", ["api"] = "APIs", ["css"] = "CSS", ["data"] = "data",
        ["devops"] = "DevOps", ["dotnet"] = ".NET", ["general"] = "technology", ["identity"] = "identity", ["ios"] = "iOS",
        ["iot"] = "IoT", ["java"] = "Java", ["javascript"] = "JavaScript", ["kotlin"] = "Kotlin", ["leadership"] = "leadership",
        ["networking"] = "networking", ["opensource"] = "open source", ["performance"] = "performance", ["php"] = "PHP",
        ["product"] = "product management", ["python"] = "Python", ["ruby"] = "Ruby", ["rust"] = "Rust", ["scala"] = "Scala",
        ["security"] = "security", ["sre"] = "reliability", ["testing"] = "testing", ["typescript"] = "TypeScript", ["ux"] = "UX"
    };

    public static IReadOnlyList<Venue> Venues { get; } = Read<Venue[]>("venues");

    /// <summary>The conferences that came with this version, by topic.</summary>
    public static IReadOnlyDictionary<string, Conference[]> Conferences { get; } = Read<Dictionary<string, Conference[]>>("conferences");

    /// <summary>What the posts of a feed are: open calls when the directory lists it under funding, otherwise just posts.</summary>
    internal static string? KindOfPosts(Source source) =>
        source.Kind == "feed" && Venues.Any(v => v.Kind == "funding" && v.Feed == source.Url) ? "funding" : null;

    private static T Read<T>(string file)
    {
        using var stream = typeof(StarterDirectory).Assembly.GetManifestResourceStream($"Xygnal.{file}.json")!;
        return JsonSerializer.Deserialize<T>(stream, JsonSerializerOptions.Web)!;
    }

    /// <summary>The venues, and each conference that is still ahead and whose call for proposals, if it has one, is open.</summary>
    internal static IReadOnlyList<Observation> Rows(IReadOnlyDictionary<string, Conference[]> conferences, DateTimeOffset now)
    {
        var today = Ranking.LocalDate(now, null);
        var rows = Venues.Select(v => ObservationReader.Validate(v.Row, now)).ToList();
        // The same event is often listed under several topics.
        foreach (var listed in conferences.SelectMany(topic => topic.Value.Select(c => (Topic: topic.Key, Conference: c)))
            .Where(x => x.Conference is { Name: not null, Url: not null } c && c.StartDate >= today && !(c.CfpEndDate < today))
            .GroupBy(x => $"{x.Conference.Url.TrimEnd('/')}/{x.Conference.StartDate.Year}", StringComparer.OrdinalIgnoreCase))
        {
            // The list is written by many people. What can't be used isn't worth more than leaving it out.
            try { rows.Add(ObservationReader.Validate(Row(listed.Key, listed.First().Conference, [.. listed.Select(x => x.Topic).Distinct()]), now)); }
            catch (RuleException) { }
        }
        return rows;
    }

    private static Observation Row(string edition, Conference c, string[] topics)
    {
        static string Day(DateOnly date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var names = topics.Select(t => Topics.GetValueOrDefault(t, t)).Order().ToArray();
        var year = $"{c.StartDate.Year}";
        var place = string.Join(", ", new[] { c.City, c.Country }.Where(p => !string.IsNullOrWhiteSpace(p)));
        var where = place == "" ? c.Online ? ", online" : "" : $" in {place}{(c.Online ? " and online" : "")}".TrimEnd('.');
        return new(c.Name.Contains(year) ? c.Name : $"{c.Name} {year}",
            $"Conference on {(names.Length == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1])}, {Day(c.StartDate)}{where}." +
                (c.CfpEndDate is { } end ? $" Call for proposals until {Day(end)}." : ""),
            c.CfpEndDate != null ? c.CfpUrl ?? c.Url : c.Url, c.CfpEndDate ?? c.StartDate, Group: edition.ToLowerInvariant(),
            Origin: "https://github.com/tech-conferences/conference-data", Kind: "event");
    }
}

/// <summary><c>Directory</c>.</summary>
public sealed class DirectoryOptions
{
    public const string SectionName = "Directory";

    /// <summary>The worker downloads the current list of conferences instead of using the bundled one.</summary>
    public bool Refresh { get; set; }
}
