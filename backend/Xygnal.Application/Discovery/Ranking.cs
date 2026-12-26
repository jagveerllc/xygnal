using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

/// <summary>
/// Scores an opportunity from its evidence: by the AI model's verdict when there is one, else by the words it shares with
/// the product's profile. Only source evidence, never inferred identities or contact information.
/// </summary>
public static class Ranking
{
    /// <summary>Evidence whose newest item is older than this counts for less.</summary>
    private const int StaleDays = 90;

    /// <summary>Whether <paramref name="text"/> has the whole words of <paramref name="phrase"/>, next to each other.</summary>
    private static bool Mentions(string[] text, string[] phrase) => phrase.Length > 0 &&
        Enumerable.Range(0, Math.Max(0, text.Length - phrase.Length + 1))
            .Any(start => text.AsSpan(start, phrase.Length).SequenceEqual(phrase));

    /// <summary>The words that a text shares with the product's profile.</summary>
    private static (string[] Subjects, string[] Everyday) Shared(Product product, string text)
    {
        var words = Vocabulary.Subjects(text);
        var shared = Vocabulary.Subjects($"{product.Audience} {product.Problem}").Where(w => Vocabulary.Has(words, w.Key))
            .ToLookup(w => Vocabulary.IsEveryday(w.Key), w => w.Value);
        return ([.. shared[false]], [.. shared[true]]);
    }

    // Two subjects, or one with an everyday word beside it, are a match. One alone counts only when somebody asks.
    private static int Strength(string[] subjects, string[] everyday) =>
        subjects.Length == 0 ? 0 : 2 * subjects.Length + everyday.Length;

    /// <summary>How much a text has in common with the product's profile, from 0.</summary>
    internal static int Strength(Product product, string text)
    {
        var (subjects, everyday) = Shared(product, text);
        return Strength(subjects, everyday);
    }

    private static string Explain(string[] matches)
    {
        string Label(string word) => word switch
        {
            "python" => "Python",
            "javascript" => "JavaScript",
            "ai" or "ux" or "js" or "api" or "css" or "html" or "ml" => word.ToUpperInvariant(),
            _ => word
        };
        var terms = matches.Select(m => $"“{Label(m)}”").ToArray();
        var phrase = terms.Length == 1 ? terms[0] : string.Join(", ", terms[..^1]) + " and " + terms[^1];
        return $"Mentions {phrase} from your product profile.";
    }

    public static DateOnly LocalDate(DateTimeOffset now, string? zone) =>
        DateOnly.FromDateTime(zone != null && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var tz)
            ? TimeZoneInfo.ConvertTime(now, tz).DateTime : now.UtcDateTime);

    /// <returns>False when it is settled whatever the fit: by a date, by the person's own rule or because a member added it.</returns>
    public static bool Apply(Opportunity item, Product product, IReadOnlyList<Signal> signals,
        IDictionary<Guid, Source> sources, DateTimeOffset now)
    {
        var latest = signals.OrderByDescending(s => s.PublishedAt ?? s.ObservedAt).ThenBy(s => s.Title).ThenBy(s => s.Key).First();
        var deadlines = signals.Where(s => s.Deadline.HasValue).Select(s => s.Deadline).Distinct().Order().ToArray();
        item.Conflict = deadlines.Length > 1 && item.VerifiedUrl == null;
        item.Title = latest.Title;
        item.Text = latest.Text;
        item.Url = item.VerifiedUrl ?? latest.Url;
        item.Deadline = item.VerifiedUrl != null ? item.VerifiedDeadline : deadlines.Length == 1 ? deadlines[0] : null;
        item.SignalCount = signals.Count;
        item.AllowExport = signals.All(s => sources[s.SourceId].AllowExport);
        item.ExpiresAt = signals.Min(s => sources[s.SourceId].ExpiresAt);

        var evidence = string.Join(" ", signals.Select(s => $"{s.Title} {s.Text}")).ToLowerInvariant();
        var tokens = Vocabulary.Tokenize(evidence);
        var (subjects, everyday) = Shared(product, evidence);
        if (Mentions(tokens, Vocabulary.Tokenize(product.Name))) subjects = [product.Name, .. subjects];
        var strength = Strength(subjects, everyday);
        var exclusion = product.Exclusions.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(e => Mentions(tokens, Vocabulary.Tokenize(e)));
        var expired = item.Deadline < LocalDate(now, item.TimeZone);
        // A place of the directory doesn't get old the way a post does, and an event has its date.
        DateTimeOffset? staleAt = item.Kind == null || latest.PublishedAt != null ? (latest.PublishedAt ?? latest.ObservedAt).AddDays(StaleDays) : null;
        var stale = staleAt <= now;
        item.StaleAt = stale ? null : staleAt;
        var resolved = new[] { "issue resolved", "already solved", "no longer looking", "submissions closed" }
            .Any(phrase => evidence.Contains(phrase));
        var direct = latest.Title.EndsWith('?') || new[] { "looking for", "call for ", "seeking ", "need help", "need a " }.Any(evidence.Contains);
        var corroborated = signals.Select(s => s.Url is null ? null : new Uri(s.Url).Host).Where(h => h != null).Distinct().Count() > 1
            && signals.Select(s => s.SourceId).Distinct().Count() > 1;
        var curated = sources[latest.SourceId].Kind == "manual";
        if (item.Fit is { } fit) (strength, direct) = fit switch { >= 3 => (5, true), 2 => (4, false), _ => (0, false) };
        var settled = exclusion != null || expired || resolved;
        var archive = settled || (!curated && strength < (direct ? 2 : 3));
        item.Score = archive ? 0 : Math.Clamp(15 + 9 * Math.Min(strength, 6) + (direct ? 15 : 0)
            + (item.Deadline.HasValue ? 12 : 0) + (corroborated ? 8 : 0) - (stale ? 30 : 0), 1, 100);
        item.Recommendation = archive ? "archive"
            : item.Conflict || stale || strength < 4 || !(direct || item.Deadline.HasValue) ? "investigate" : "act";
        item.Reason = exclusion != null ? $"Excluded by “{exclusion}”." : expired ? "The listed deadline has passed."
            : resolved ? "The source suggests this is resolved."
            : strength > 0 ? item.FitReason ?? Explain([.. subjects.Concat(everyday).Take(4)])
            : curated ? "Added by a workspace member." : "No direct match to this product’s audience or problem.";
        if (item.Conflict) item.Reason += " Sources disagree about the deadline.";
        if (stale) item.Reason += " The evidence is over " + StaleDays + " days old.";
        if (corroborated) item.Reason += " More than one site is cited.";
        item.NextStep = archive ? "Keep for reference only."
            : item.Conflict ? "Verify the deadline and time zone with the organizer."
            : item.VerifiedUrl != null ? "Review the confirmed rules before assigning work."
            : item.Deadline.HasValue ? "Check eligibility and submission rules with the organizer."
            : item.Kind switch
            {
                "launch" => "Read its rules, then submit the product.",
                "newsletter" or "podcast" => "Get to know a few issues, then pitch something its audience can use.",
                "funding" => "Check who can apply and when the next round closes.",
                "group" => "Read its rules and join in before you mention the product.",
                _ => null
            } ?? (direct ? "Check that the request is open and replies are welcome."
            : "Review the source and confirm the audience fit.");
        return !settled && !curated;
    }
}
