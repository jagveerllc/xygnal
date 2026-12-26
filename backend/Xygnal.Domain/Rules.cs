using System.Diagnostics.CodeAnalysis;

namespace Xygnal.Domain;

public static class Rules
{
    /// <summary>The stored form of a text that people or sources supply: trimmed, or null when nothing is left.</summary>
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// The trimmed text, checked for its length and for control characters other than tabs and line breaks, which
    /// <paramref name="singleLine"/> refuses too. With a <paramref name="min"/> of 0 it may be empty.
    /// </summary>
    public static string Text(string? value, int min, int max, string field, bool singleLine = false)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0 && min > 0) throw new RuleException(400, $"{field} is required.");
        if (text.Length < min || text.Length > max)
            throw new RuleException(400, min > 1 ? $"{field} must contain {min:N0}–{max:N0} characters."
                : $"{field} can have at most {max:N0} characters.");
        if (text.Any(c => char.IsControl(c) && (singleLine || c is not ('\r' or '\n' or '\t'))))
            throw new RuleException(400, $"{field} can't contain control characters.");
        return text;
    }

    public static void Require([DoesNotReturnIf(false)] bool allowed,
        string message = "This action is unavailable for your current access.")
    {
        if (!allowed) throw new RuleException(403, message);
    }

    /// <summary>Refuses a change made from an older version of the record than the stored one.</summary>
    public static void Revision(int current, int? expected)
    {
        if (current != expected) throw new RuleException(409, "This changed since you opened it. Refresh and try again.");
    }
}
