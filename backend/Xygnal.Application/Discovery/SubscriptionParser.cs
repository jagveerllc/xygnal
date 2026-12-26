using System.Net;
using System.Text.RegularExpressions;
using Jagveer.Platform.Runtime.Feeds;
using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

public static partial class SubscriptionParser
{
    [GeneratedRegex(@"<[^>]*>", RegexOptions.NonBacktracking)]
    private static partial Regex Tags();

    /// <summary>The text without tags, on one line and cut to <paramref name="length"/>.</summary>
    internal static string Plain(string? value, int length) =>
        Cut(string.Join(' ', WebUtility.HtmlDecode(Tags().Replace(value ?? "", " ")).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), length);

    internal static string Cut(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    /// <summary>Only the public title, description and an excerpt of the text. Embedded resources are never run or requested.</summary>
    /// <exception cref="InvalidDataException">It is empty.</exception>
    public static WebPage ReadPage(string body)
    {
        foreach (var element in new[] { "script", "style", "noscript", "svg" })
            body = Regex.Replace(body, $@"<{element}\b[^>]*>.*?</{element}\s*>", "", Page);
        if (string.IsNullOrWhiteSpace(body)) throw new InvalidDataException("No text found.");
        var about = Regex.Match(body, @"<meta\b[^>]*\b(name|property)\s*=\s*[""']?(og:)?description\b[^>]*>", Page).Value;
        return new(Plain(Title(body), 300),
            Plain(Regex.Match(about, @"\bcontent\s*=\s*(""(?<text>[^""]*)""|'(?<text>[^']*)')", Page).Groups["text"].Value, 1000), Plain(body, 4000));
    }

    /// <summary>Each part is searched for once, so a page of nothing but starts takes no longer than any other.</summary>
    private static string Title(string body)
    {
        var open = body.IndexOf("<title", StringComparison.OrdinalIgnoreCase);
        var start = open < 0 ? -1 : body.IndexOf('>', open);
        var end = start < 0 ? -1 : body.IndexOf("</title", start, StringComparison.OrdinalIgnoreCase);
        return end < 0 ? "" : body[(start + 1)..end];
    }

    private const RegexOptions Page = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    public static (List<Observation> Items, List<RowError> Errors) Parse(Source source, string body, DateTimeOffset now)
    {
        if (source.Kind == "page")
        {
            var page = ReadPage(body);
            return ([ObservationReader.Validate(new(page.Title != "" ? page.Title : source.Name, page.Text, source.Url, Key: "page"), now)], []);
        }

        var feed = Feed.Read(body, new Uri(source.Url!));
        var items = new List<Observation>();
        var errors = new List<RowError>();
        var rows = feed.Withdrawn.Select(gone => new Observation("", Key: gone.Id, UpdatedAt: gone.At, Withdrawn: true))
            .Concat(feed.Items.Select(item => new Observation(Cut(item.Title, 300), Cut(item.Summary, 4000), item.Url?.AbsoluteUri,
                Key: item.Id, Origin: source.Url, PublishedAt: item.PublishedAt, UpdatedAt: item.UpdatedAt)));
        foreach (var (index, row) in rows.Index())
        {
            if (index == CsvFile.MaxRows)
            {
                errors.Add(new(index + 1, "Feed has more entries than the import window."));
                break;
            }
            try { items.Add(ObservationReader.Validate(row, now)); }
            catch (RuleException e) { errors.Add(new(index + 1, e.Message)); }
        }
        return (items, errors);
    }
}
