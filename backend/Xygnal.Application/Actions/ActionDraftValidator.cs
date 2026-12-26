namespace Xygnal.Application.Actions;

/// <summary>What a draft may contain. A connected draft must be complete, because approving it sends it unchanged.</summary>
public sealed class ActionDraftValidator : AbstractValidator<ActionDraft>
{
    public ActionDraftValidator()
    {
        RuleFor(x => x.Title).Text(1, 160, "Title", singleLine: true);
        RuleFor(x => x.Body).Text(0, 10_000, "Text");
        RuleFor(x => x.Subject).Text(0, 200, "Subject", singleLine: true);
        RuleFor(x => x.Destination).Text(0, 2048, "Destination", singleLine: true);
        RuleFor(x => x.Destination).Must(IsHttps).WithMessage("Use an HTTPS destination without credentials.");
        RuleFor(x => x.AltText).Text(0, 1000, "Alt text", singleLine: true);
        RuleFor(x => x.Channel).Must(channel => channel == null || Channel.All.Contains(channel)).WithMessage("Unknown channel.");
        RuleFor(x => x.Cost).Must(cost => cost is >= 0 and <= 999_999_999m && decimal.Round(cost, 2) == cost)
            .WithMessage("Use a non-negative cost with at most two decimals.");
        RuleFor(x => x.Currency).Must(currency => currency == null || currency.Length == 3 && currency.All(char.IsAsciiLetter))
            .WithMessage("Use a three-letter currency.");
        RuleFor(x => x.ImageBase64).Must((draft, image) => draft.Channel == Channel.Instagram ||
            image == null && Rules.Clean(draft.AltText) == null).WithMessage("Only Instagram accepts images.");
        RuleFor(x => x.ReplyToId).Must((draft, reply) => reply == null || draft.Channel == Channel.Caxadia)
            .WithMessage("Replies are available for Caxadia only.");
        When(x => x.ConnectionId == null, () => RuleFor(x => x.ConnectionId).Must((draft, _) =>
                draft is { ContactId: null, Audience: null, ReplyToId: null, ImageBase64: null } && draft.Channel != Channel.Resend)
            .WithMessage("A manual handoff cannot bind an account or recipient."))
            .Otherwise(Connected);
    }

    private void Connected()
    {
        RuleFor(x => x.Destination).Must(destination => Rules.Clean(destination) == null)
            .WithMessage("Put links in the post itself. The account determines the destination.");
        RuleFor(x => x.ContactId).Must((draft, contact) => (draft.Channel == Channel.Resend) == (contact != null))
            .WithMessage("Select one opted-in contact for Resend only.");
        RuleFor(x => x.Audience).Must((draft, audience) => draft.Channel switch
        {
            Channel.Caxadia => audience is "instance" or "team",
            Channel.Resend => audience == "recipient",
            _ => audience == "public"
        }).WithMessage("Choose an explicit supported audience.");
        RuleFor(x => x.Subject).Must(subject => Rules.Clean(subject) != null).When(x => x.Channel == Channel.Resend)
            .WithMessage("Enter an email subject.");
        RuleFor(x => x.Subject).Must(subject => Rules.Clean(subject) == null).When(x => x.Channel != Channel.Resend)
            .WithMessage("Only email uses a subject.");
        RuleFor(x => x.AltText).Must(text => Rules.Clean(text) != null).When(x => x.Channel == Channel.Instagram)
            .WithMessage("Describe your image in the alt text.");
        RuleFor(x => x.Body).Must(body => Rules.Clean(body) != null).WithMessage("Include the complete text.");
        RuleFor(x => x.Body).Must((draft, body) => Length(draft.Channel, Rules.Clean(body) ?? "") <= MaxLength(draft.Channel))
            .WithMessage(draft => $"Shorten this post to fit the channel limit ({MaxLength(draft.Channel)}).");
    }

    private static bool IsHttps(string? destination) => Rules.Clean(destination) is not { } text ||
        Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps && url.UserInfo == "" && url.Host != "";

    private static int MaxLength(string? channel) => channel switch
    {
        Channel.Instagram => 2200,
        Channel.Caxadia => 500,
        Channel.LinkedIn => 3000,
        Channel.X => 280,
        _ => 10_000
    };

    // X counts every link as 23 characters and wide scripts double. Conservative bounds, so that nothing is cut off.
    private static int Length(string? channel, string body) => channel != Channel.X ? body.Length :
        body.Split((char[]?)null).Sum(word =>
            Uri.TryCreate(word, UriKind.Absolute, out var url) && url.Scheme is "http" or "https"
                ? Math.Max(23, word.Length) : word.Sum(c => c <= 0x10ff ? 1 : 2)) + body.Count(char.IsWhiteSpace);
}
