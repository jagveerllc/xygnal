namespace Xygnal.Domain;

public sealed class Product
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string Audience { get; set; } = "";
    public string Problem { get; set; } = "";
    public string Exclusions { get; set; } = "";
    public string Goal { get; set; } = "";

    /// <summary>What a good match is in the maker's words, for the AI model that matches posts.</summary>
    public string Rule { get; set; } = "";

    /// <summary>Who the maker is and what they have to show, for drafts.</summary>
    public string Kit { get; set; } = "";
    public bool IsSample { get; set; }

    /// <summary>Match its posts by words only, without the AI model.</summary>
    public bool WordsOnly { get; set; }

    /// <summary>The earliest time to ask the AI model again, after a failure or <see cref="MatchProblem"/>.</summary>
    public DateTimeOffset? MatchAfter { get; set; }

    /// <summary>The problem code that keeps the AI model from matching, for the people who can do something about it.</summary>
    public string? MatchProblem { get; set; }
    public int Revision { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}
