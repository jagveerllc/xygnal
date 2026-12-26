using System.Net.Mail;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>The checks that campaign, contact and event requests share.</summary>
internal static class GrowthRules
{
    public static readonly string[] Stages = ["interested", "evaluating", "activated", "closed"];

    public static void RequireAdmin(Actor actor) => Rules.Require(actor.IsAdmin && !actor.IsDelegated,
        "Sign in as a workspace admin to manage contacts or event keys.");

    public static void RequireMember(Actor actor) => Rules.Require(actor.IsMember && !actor.IsDelegated,
        "Sign in as a workspace member to manage campaigns.");

    /// <summary>What a report covers: the last 30 days, unless it says so.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) Period(DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now)
    {
        var end = (to ?? now).ToUniversalTime();
        if (end.Year < 2) throw new RuleException(400, "Choose a valid date range.");
        var start = from?.ToUniversalTime() ?? end.AddDays(-30);
        return start < end && end - start <= TimeSpan.FromDays(367) ? (start, end)
            : throw new RuleException(400, "Choose a reporting window of up to one year.");
    }

    public static bool IsAddress(string? value) => value?.Trim() is { Length: > 0 and <= 254 } text &&
        !text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) &&
        MailAddress.TryCreate(text, out var mail) && mail.Host.Contains('.') && mail.Address == text;

    // Stored with contacts and opt-outs, so its form must never change.
    public static string AddressKey(Guid productId, string address) =>
        Hashing.Sha256Json(new { productId, email = address.Trim().ToUpperInvariant() });

    public static async Task<Contact> GetAsync(this DbSet<Contact> contacts, Actor actor, Guid id, CancellationToken ct) =>
        await contacts.SingleOrDefaultAsync(c => c.WorkspaceId == actor.WorkspaceId && c.Id == id, ct)
        ?? throw new RuleException(404, "Contact not found.");
}
