namespace Xygnal.Application.Research;

/// <summary>
/// Whether the workspace can ask a question now, and why not. <see cref="Remaining"/> counts today's questions. It is null where usage is unlimited.
/// <see cref="Upgrade"/>: another plan includes research. <see cref="Offer"/>: where to buy it, when it is sold separately.
/// </summary>
public sealed record ResearchAvailability(bool Enabled, string? Reason, int? Remaining, int MaxLength, bool Upgrade,
    string? Offer);

/// <summary>An answer as it is shown once. It is never stored.</summary>
public sealed record GroundedAnswer(string Answer, bool Grounded, Citation[] Citations, string? SuggestionsHtml);

public sealed record Citation(string Title, string Url);
