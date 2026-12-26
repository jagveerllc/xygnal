using System.Text.RegularExpressions;

namespace Xygnal.Application.Discovery;

/// <summary>Splits texts into words and compares them by their stem, so that "invoicing" is about "invoices".</summary>
internal static partial class Vocabulary
{
    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}+#-]*", RegexOptions.NonBacktracking)]
    private static partial Regex Tokens();

    // First: the word lists below are stemmed when the class loads.
    private static readonly string[] Endings =
        ["ations", "ation", "ings", "ing", "ment", "ers", "er", "ors", "or", "ed", "ly"];

    /// <summary>Words that say nothing about a subject.</summary>
    private static readonly HashSet<string> Ignored = Split("""
        about after all also and any are because been before being but can could did does down each every find for from get got
        had has have here how into its just like many more most much need new not off one only other our out over own per same
        should some such than that the their them then there these they this those three too two under using very via want was
        were what when where which while who why will with would you your
        """);

    /// <summary>Everyday words. They support a match on a subject, but are none on their own.</summary>
    private static readonly HashSet<string> Everyday = Split("""
        able accept accurate active add age agency allow always answer app application ask automatic available back bad base
        behave best better big board book build business buy call care case change cheap check choose city class clear client
        close come common community company complete contract copy cost course create current customer daily data date day deal
        decide deliver different digital early easy end enough event example experience explain eye fact fast fee few file fill
        fit fix follow food form free friend full fun game general give good great group grow guide hand happen hard head hear
        help high hold home host hour house idea important improve include independent interactive issue job keep kind know large
        last late launch lead learn leave less level life line list listen little live local long look lose lot love low main
        make manage manager market matter mean meet member message mind money month move name national near never news next night
        note number offer office old online open order organize owner page part pay people person phone photo pick place plan play
        point possible post power present price problem product professional program project proof public put question quick quiet
        read ready real record report request result return review right risk room rule run safe sale save say school search see
        sell send service set share shop short show side simple single site small social software solo sort space special spend
        staff stand start state stay step stock stop store story student study support sure system take talk task team tell term
        test thing think time tip today together tool top track trade train travel trip true try turn type understand update use
        user value video view visit wait walk watch way web website week well whole win word work world worry worth write wrong
        year young
        """).Select(Stem).ToHashSet();

    private static HashSet<string> Split(string words) =>
        words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet();

    /// <summary>The words of a text in order, in lower case and in the singular.</summary>
    public static string[] Tokenize(string text) => [.. Tokens().Matches(text.ToLowerInvariant()).Select(m => Singular(m.Value))];

    /// <summary>The words of a text that mean something, by their stem.</summary>
    public static Dictionary<string, string> Subjects(string text)
    {
        var words = new Dictionary<string, string>();
        foreach (var word in Tokenize(text))
            if (word.Length > 2 && !Ignored.Contains(word) || word is "ai" or "ux" or "js") words.TryAdd(Stem(word), word);
        return words;
    }

    public static bool IsEveryday(string stem) => Everyday.Contains(stem);

    /// <summary>The same stem, or a longer form of it such as "postgresql" for "postgres".</summary>
    public static bool Has(IReadOnlyDictionary<string, string> words, string stem) => words.ContainsKey(stem) ||
        stem.Length >= 6 && words.Keys.Any(word => word.Length >= 6 && (word.StartsWith(stem) || stem.StartsWith(word)));

    private static string Singular(string word) => word switch
    {
        "news" or { Length: <= 3 } => word,
        [.., 'i', 'e', 's'] => word.Length > 4 ? word[..^3] + "y" : word[..^1],
        [.., 's' or 'u' or 'i', 's'] => word,
        [.., 's'] => word[..^1],
        _ => word
    };

    private static string Stem(string word)
    {
        word = Singular(word);
        var ending = Endings.FirstOrDefault(e => word.Length - e.Length >= 4 && word.EndsWith(e));
        if (ending != null) word = word[..^ending.Length];
        return word switch
        {
            { Length: <= 4 } => word,
            [.., 'e'] => word[..^1],
            [.., 'i'] => word[..^1] + "y",
            [.., var a, var b] when a == b && a is not ('s' or 'l') => word[..^1],
            _ => word
        };
    }
}
