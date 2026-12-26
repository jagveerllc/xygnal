using Microsoft.Extensions.Options;

namespace Xygnal.Application.Growth;

/// <summary>Settings from the <c>Growth</c> configuration section. Both retention periods are off (0) by default.</summary>
public sealed class GrowthOptions
{
    public const string SectionName = "Growth";

    /// <summary>Days after which a contact that nobody changed is erased.</summary>
    public int ContactRetentionDays { get; set; }

    /// <summary>Days after which product events are deleted. Events may arrive up to 90 days late.</summary>
    public int EventRetentionDays { get; set; }
}

public sealed class GrowthOptionsValidator : IValidateOptions<GrowthOptions>
{
    public ValidateOptionsResult Validate(string? name, GrowthOptions options)
    {
        var failures = new List<string>();
        if (options.ContactRetentionDays is < 0 or > 3650)
            failures.Add("Growth:ContactRetentionDays must be 1 to 3650, or 0 to keep contacts.");
        if (options.EventRetentionDays != 0 && options.EventRetentionDays is < 91 or > 3650)
            failures.Add("Growth:EventRetentionDays must be 91 to 3650, or 0 to keep events.");
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
