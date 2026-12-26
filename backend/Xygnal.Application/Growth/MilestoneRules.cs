namespace Xygnal.Application.Growth;

/// <summary>What a signed product event may say. Checked after its signature, so it isn't a request validator.</summary>
internal static class MilestoneRules
{
    public static void Check(Milestone e, DateTimeOffset now)
    {
        if (!e.Consent || e.EventId == Guid.Empty || e.Kind is not ("visit" or "signup" or "activation" or "sale" or "refund")
            || e.OccurredAt > now.AddMinutes(5) || e.OccurredAt < now.AddDays(-90))
            throw new RuleException(400, "Expected a consented milestone from the last 90 days.");
        if (e.Kind is "sale" or "refund")
        {
            if (e.Currency != "USD" || e.AmountCents is null or < 1 or > 100_000_000_000 ||
                (e.Kind == "refund") != e.SaleId.HasValue || e.SaleId == Guid.Empty || e.SaleId == e.EventId)
                throw new RuleException(400, "Specify positive USD cents and the original sale ID for refunds only.");
        }
        else if (e.Currency != null || e.AmountCents != null || e.SaleId != null)
            throw new RuleException(400, "Only sales and refunds include payment data.");
        if (!ValidTouch(e.Reference, e.TouchedAt, e.OccurredAt) || !ValidTouch(e.FirstReference, e.FirstTouchedAt, e.OccurredAt)
            || e.FirstTouchedAt > e.TouchedAt || e.FirstReference != null && e.Reference == null
            || e.Kind == "refund" && e.Reference != null)
            throw new RuleException(400, "Invalid campaign reference or touch time.");
    }

    private static bool ValidTouch(string? reference, DateTimeOffset? at, DateTimeOffset occurredAt) =>
        reference == null ? at == null :
        reference.Length == 32 && reference.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        at != null && at <= occurredAt;
}
