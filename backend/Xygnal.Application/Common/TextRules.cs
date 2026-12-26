namespace Xygnal.Application.Common;

public static class TextRules
{
    // Rules.Text as a validator rule, with the same message.
    public static IRuleBuilderOptionsConditions<T, string?> Text<T>(this IRuleBuilder<T, string?> rule, int min, int max, string field,
        bool singleLine = false) =>
        rule.Custom((value, context) =>
        {
            try { Rules.Text(value, min, max, field, singleLine); }
            catch (RuleException error) { context.AddFailure(error.Message); }
        });
}
