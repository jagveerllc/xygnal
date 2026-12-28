using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using AiRequest = Xygnal.Domain.Ai.AiRequest;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Xygnal.Application.Ai;

/// <summary>
/// Asks the AI model for something a person wants now: within the workspace's limit for the day, paid from its usage, and
/// free when nothing comes back. What is asked and answered is never stored or logged.
/// </summary>
public sealed class AiRequests(IXygnalDbContext db, IUsageMeter meter, IAiClient ai, AiModels models, IOptions<AiLimits> limits, TimeProvider clock,
    ILogger<AiRequests> log)
{
    /// <summary>The longest that somebody may wait: less than the 180 seconds that a proxy in front of the API has to allow.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(170);

    /// <summary>For what the model reads. Other scripts stay readable, and cost fewer tokens than escapes.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>How often the workspace may still ask today, at least once. Null: as often as it wants, for its usage is unlimited.</summary>
    /// <exception cref="RuleException">Not now.</exception>
    /// <exception cref="FeatureNotIncludedException">Not on this plan.</exception>
    public async Task<int?> RemainingAsync(Actor actor, CancellationToken ct)
    {
        Rules.Require(actor.IsMember && !actor.IsDelegated, "Ask AI as a member, in the app.");
        if (!models.Enabled) throw new FeatureDisabledException("ai");
        actor.Plan.RequireFeature("ai", "This workspace's plan doesn't include AI.");
        if (actor.Plan.UsageUnlimited) return null;
        var now = clock.GetUtcNow();
        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var daily = limits.Value.DailyRequests;
        var remaining = daily - await db.AiRequests.CountAsync(r => r.WorkspaceId == actor.WorkspaceId && r.At >= today, ct);
        return remaining > 0 ? remaining : throw new RuleException(429,
            $"This workspace has used its {daily} questions and drafts for today. Try again tomorrow.");
    }

    /// <summary>Writes a text for each of <paramref name="fields"/> from <paramref name="material"/>, which may hold strangers' text.</summary>
    /// <param name="name">What is written, for the log.</param>
    public Task<IReadOnlyDictionary<string, string>> WriteAsync(Actor actor, AiModel model, string name, string instruction, object material,
        string[] fields, CancellationToken ct) => AskAsync(actor, model, AiLimits.ReserveDraft(model), searches: 0, async asking =>
    {
        // As JSON, so that a stranger's text can't end its own quotation.
        var answer = await ai.AskAsync(new(instruction, JsonSerializer.Serialize(material, Json), name,
            Root(Obj([.. fields.Select(field => Req(field, Str()))])), AiLimits.DraftOutput) { Model = model, Patience = Longest }, asking);
        // PostgreSQL stores no NUL.
        var texts = fields.ToDictionary(field => field, field => answer.Json.GetProperty(field).GetString()!.Replace("\0", "").Trim());
        if (texts.Values.All(text => text == "")) throw new AiAnswerException("The model wrote nothing.", answer.Usage);
        return new AiResult<IReadOnlyDictionary<string, string>>(texts, answer.Usage);
    }, ct);

    /// <param name="units">The most AI token units it can take, as the person was shown.</param>
    /// <param name="searches">The most searches it can run.</param>
    public async Task<T> AskAsync<T>(Actor actor, AiModel model, long units, int searches,
        Func<CancellationToken, Task<AiResult<T>>> ask, CancellationToken ct) where T : class
    {
        var request = new AiRequest { WorkspaceId = actor.WorkspaceId, At = clock.GetUtcNow() };
        // Two requests at once can't both be the day's last: the second waits here, then counts the first.
        await using (var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct))
        {
            await RemainingAsync(actor, ct);
            db.AiRequests.Add(request);
            await db.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);
        }

        // From here it runs to its end on the server, also when the person closes the tab. Every outside call has a timeout
        // of its own.
        var asked = false;
        try
        {
            // Leaving this block charges what was used, or nothing without an answer to show.
            await using var tokens = await HoldAsync("ai_tokens", units);
            await using var queries = searches > 0 ? await HoldAsync("grounding_queries", searches) : null;
            AiResult<T> answer;
            try { answer = await ask(CancellationToken.None); }
            catch (AiRefusedException refused)
            {
                log.LogWarning(refused, "AI request {Request} was refused", request.Id);
                throw refused.StatusCode == HttpStatusCode.TooManyRequests
                    ? new RuleException(429, "The AI provider's quota is used up for now. Try again later.")
                    : new RuleException(503, "The AI provider refused this request. The app's log says why.");
            }
            catch (AiAnswerException useless)
            {
                // No answer to show costs nothing, even though the provider charges for it.
                asked = true;
                throw new RuleException(422, useless.Declined
                    ? "The AI model declined this. You weren't charged for it. Try it in other words."
                    : "The AI model didn't return a complete answer. You weren't charged for it. Try something shorter.");
            }
            catch (Exception e)
            {
                asked = true;
                log.LogWarning("AI request {Request} ended without an answer ({Failure})", request.Id, e.GetType().Name);
                throw new RuleException(503, "The AI model didn't finish this. You weren't charged for it. Try again.");
            }

            asked = true;
            // Never charge more than the most the person was shown.
            var used = model.Weigh(answer.Usage) ?? units;
            if (used > units || answer.Searches > searches)
                log.LogWarning("AI request {Request} used {Units} units and {Searches} searches, more than the {HeldUnits} " +
                    "and {HeldSearches} held. The rest isn't charged", request.Id, used, answer.Searches, units, searches);
            tokens.Use(Math.Min(used, units));
            queries?.Use(Math.Min(answer.Searches, searches));
            return answer.Result;
        }
        finally
        {
            if (!asked) await ForgetAsync(request);
        }

        Task<UsageHold> HoldAsync(string name, decimal quantity) => meter.ReserveAsync(
            actor.ExternalId, actor.Subject, name, quantity, $"request-{request.Id:N}-{name}", CancellationToken.None);
    }

    /// <summary>What was refused before anything ran doesn't count toward the day.</summary>
    private async Task ForgetAsync(AiRequest request)
    {
        db.AiRequests.Remove(request);
        try { await db.SaveChangesAsync(CancellationToken.None); }
        catch (Exception e) { log.LogWarning(e, "AI request {Request} never started, but still counts for today", request.Id); }
    }
}
