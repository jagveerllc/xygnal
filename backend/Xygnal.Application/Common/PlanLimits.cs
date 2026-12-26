namespace Xygnal.Application.Common;

/// <summary>The limits of a plan that count something, with a sentence about what to do.</summary>
public static class PlanLimits
{
    /// <summary>Refuses one more when there are already <paramref name="count"/> and the plan has no room.</summary>
    /// <exception cref="LimitReachedException">402</exception>
    public static void RequireRoom(this Actor actor, string limit, int count) =>
        actor.Plan.RequireBelowLimit(limit, count, Describe(limit, actor.Plan.Limit(limit) ?? 0));

    private static string Describe(string limit, int max)
    {
        var (one, many, remedy) = limit switch
        {
            "products" => ("product", "products", "Delete one or upgrade."),
            "sources" => ("connected source", "connected sources", "Remove one or upgrade."),
            "contacts" => ("contact", "contacts", "Remove one or upgrade."),
            "messages" => ("message a month", "messages a month", "Upgrade or wait until next month."),
            "events" => ("product event a month", "product events a month", "Upgrade or wait until next month."),
            _ => throw new ArgumentOutOfRangeException(nameof(limit))
        };
        return max == 0 ? $"This workspace's plan doesn't include {many}. Upgrade to add them."
            : $"This workspace has reached its limit of {max} {(max == 1 ? one : many)}. {remedy}";
    }
}
