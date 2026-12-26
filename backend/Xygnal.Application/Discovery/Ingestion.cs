using System.Text.Json;
using Xygnal.Application.Actions;
using Xygnal.Application.Products;
using Xygnal.Domain.Discovery;

namespace Xygnal.Application.Discovery;

/// <summary>
/// Turns observations into signals and opportunities, and keeps the opportunities right when a signal, a source or the
/// product's profile changes. The caller saves.
/// </summary>
public sealed class Ingestion(IXygnalDbContext db, TimeProvider clock)
{
    private DateTimeOffset Now => clock.GetUtcNow();

    internal static void ResetVerification(Opportunity o)
    {
        o.VerifiedUrl = o.TimeZone = null;
        o.VerifiedDeadline = null;
    }

    internal static void Scrub(Opportunity o)
    {
        ResetVerification(o);
        o.Title = o.Text = o.Reason = o.NextStep = "";
        o.Url = o.FitReason = null;
        o.OwnerId = null;
        o.Fit = null;
        o.Unjudged = false;
        o.Deadline = null;
        o.SnoozeUntil = o.ExpiresAt = o.StaleAt = null;
        o.AllowExport = o.Conflict = false;
        o.Score = o.SignalCount = 0;
    }

    /// <summary>Scores an opportunity and says whether the AI model should look at it.</summary>
    /// <param name="changed">The evidence or the profile isn't what the model saw. The words decide until it has looked again.</param>
    private void Rank(Opportunity o, Product product, IReadOnlyList<Signal> signals, IDictionary<Guid, Source> sources, bool changed)
    {
        if (changed || product.WordsOnly) (o.Fit, o.FitReason) = (null, null);
        var open = Ranking.Apply(o, product, signals, sources, Now) && o.Fit == null && !product.WordsOnly && !product.IsSample
            && signals.All(s => SourceRules.IsFetched(sources[s.SourceId].Kind));
        // Once taken off the list, the model has it, or its answer about it couldn't be read. Asking again costs again.
        o.Unjudged = open && (changed || o.Unjudged || o.JudgedAt == null);
    }

    /// <summary>Scores an opportunity again, after time passed or somebody decided something about it.</summary>
    /// <param name="rows">Its evidence, when that changed too.</param>
    internal async Task RecalculateAsync(Opportunity o, CancellationToken ct, List<Signal>? rows = null)
    {
        var changed = rows != null;
        var product = await db.Products.GetAsync(o.WorkspaceId, o.ProductId, ct);
        var sources = await db.Sources.Where(s => s.WorkspaceId == o.WorkspaceId && s.ProductId == o.ProductId)
            .ToDictionaryAsync(s => s.Id, ct);
        rows ??= await db.Signals.Where(s => s.WorkspaceId == o.WorkspaceId && s.OpportunityId == o.Id).ToListAsync(ct);
        Rank(o, product, rows, sources, changed);
    }

    /// <summary>Ranks the product's opportunities again, or only those that one source supports.</summary>
    /// <param name="changed">The profile now describes the product differently.</param>
    public async Task RematchAsync(Product product, CancellationToken ct, Guid? sourceId = null, bool changed = false)
    {
        var sources = await db.Sources.Where(s => s.WorkspaceId == product.WorkspaceId && s.ProductId == product.Id)
            .ToDictionaryAsync(s => s.Id, ct);
        var rows = await db.Signals.Where(s => s.WorkspaceId == product.WorkspaceId && s.ProductId == product.Id).ToListAsync(ct);
        var groups = rows.ToLookup(s => s.OpportunityId);
        var items = await db.Opportunities.Where(o => o.WorkspaceId == product.WorkspaceId && o.ProductId == product.Id
            && o.Status != "withdrawn" && o.Status != "merged").ToListAsync(ct);
        foreach (var item in items)
        {
            if (!groups[item.Id].Any(s => sourceId == null || s.SourceId == sourceId)) continue;
            Rank(item, product, groups[item.Id].ToList(), sources, changed);
            // A decision or an approval that somebody is making stays valid while they see the same.
            if (db.Entry(item).Properties.All(p => !p.IsModified || p.Metadata.Name == nameof(Opportunity.Unjudged))) continue;
            item.Revision++;
            item.UpdatedAt = Now;
        }
    }

    private async Task PurgeDerivedAsync(Opportunity o, CancellationToken ct)
    {
        await Outreach.WithdrawAsync(db, o, Now, ct);
        db.Reviews.RemoveRange(await db.Reviews.Where(r => r.WorkspaceId == o.WorkspaceId
            && r.OpportunityId == o.Id).ToListAsync(ct));
        Scrub(o);
    }

    /// <summary>Records who decided what about an opportunity, or that its source changed.</summary>
    internal void Record(Opportunity o, Guid by, string decision, string? reason) => db.Reviews.Add(new ReviewEvent
    {
        WorkspaceId = o.WorkspaceId, OpportunityId = o.Id, By = by, At = Now, Decision = decision, Reason = reason
    });

    // Compare the provider's stable key separately from the event's edition/group key. A listing can
    // gain another reference, or change its deadline, without creating a new decision or task.
    internal async Task<ImportResult> IngestAsync(Product product, Source source, IReadOnlyList<Observation> input,
        List<RowError> errors, bool preview, CancellationToken ct)
    {
        if (source.WorkspaceId != product.WorkspaceId || source.ProductId != product.Id)
            throw new RuleException(404, "Source not found.");
        // The directory names every place it knows, so one that it no longer has is gone. An event leaves by its date.
        if (source.Kind == "directory")
        {
            var places = input.Select(row => row.Url).ToHashSet();
            var gone = await db.Signals.Where(s => s.WorkspaceId == source.WorkspaceId && s.SourceId == source.Id
                && s.Deadline == null && !places.Contains(s.Url)).ToListAsync(ct);
            input = [.. input, .. gone.Select(s => new Observation(s.Title, Url: s.Url, Withdrawn: true))];
        }
        var kind = StarterDirectory.KindOfPosts(source);
        var now = Now;
        var keys = input.Select(row => Hashing.Sha256(row.Key ?? ObservationReader.GroupKey(row))).Distinct().ToArray();
        var stored = await db.Signals.Where(s => s.WorkspaceId == source.WorkspaceId && s.SourceId == source.Id
            && keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, ct);
        var groups = input.Select(ObservationReader.GroupKey).Distinct().ToArray();
        var ids = stored.Values.Select(s => s.OpportunityId).Distinct().ToArray();
        var items = await db.Opportunities.Where(o => o.WorkspaceId == product.WorkspaceId && o.ProductId == product.Id
            && (groups.Contains(o.Key) || ids.Contains(o.Id))).ToListAsync(ct);
        var byKey = items.ToDictionary(o => o.Key);
        var byId = items.ToDictionary(o => o.Id);
        var seen = new Dictionary<string, string>();
        var changed = new HashSet<Guid>();
        var removed = new HashSet<Guid>();
        var touched = new List<Observation>();
        var created = 0;
        var updated = 0;
        var duplicates = 0;
        var index = 0;
        Guid? opportunityId = null;
        foreach (var row in input)
        {
            ++index;
            var group = ObservationReader.GroupKey(row);
            var key = Hashing.Sha256(row.Key ?? group);
            var fingerprint = Hashing.Sha256(JsonSerializer.Serialize(row with { UpdatedAt = null }));
            if (!seen.TryAdd(key, fingerprint))
            {
                if (seen[key] == fingerprint) ++duplicates;
                else errors.Add(new(index, "Conflicting rows use the same key. Only the first can be processed."));
                continue;
            }
            stored.TryGetValue(key, out var signal);
            opportunityId = signal?.OpportunityId;
            if (signal?.Fingerprint == fingerprint)
            {
                // A newer timestamp on unchanged content advances the replay watermark
                // without creating an editorial revision or invalidating verification.
                if (!preview && row.UpdatedAt.HasValue &&
                    (!signal.SourceUpdatedAt.HasValue || row.UpdatedAt > signal.SourceUpdatedAt))
                    signal.SourceUpdatedAt = row.UpdatedAt;
                ++duplicates;
                continue;
            }
            if (source.Kind == "feed" && signal?.SourceUpdatedAt != null && row.UpdatedAt == null)
            {
                errors.Add(new(index, "A previously dated feed entry needs a valid update time."));
                continue;
            }
            if (signal?.SourceUpdatedAt > row.UpdatedAt || row.Withdrawn && signal == null)
            {
                ++duplicates;
                continue;
            }
            if (source.Kind == "feedback" && signal != null && !row.Withdrawn)
                throw new RuleException(409, "A different observation already used that event ID.");
            if (signal == null) ++created;
            else ++updated;
            if (touched.Count < 10) touched.Add(row);
            if (preview) continue;
            Opportunity o;
            if (signal != null)
            {
                o = byId[signal.OpportunityId];
                if (row.Withdrawn)
                {
                    removed.Add(o.Id);
                    db.Signals.Remove(signal);
                    source.ItemCount--;
                    continue;
                }
                db.SignalRevisions.Add(new SignalRevision
                {
                    WorkspaceId = product.WorkspaceId, SignalId = signal.Id, Revision = signal.Revision,
                    Title = signal.Title, Text = signal.Text, Url = signal.Url,
                    Deadline = signal.Deadline, ObservedAt = signal.ObservedAt
                });
                signal.Revision++;
            }
            else
            {
                if (!byKey.TryGetValue(group, out o!))
                {
                    o = new() { WorkspaceId = product.WorkspaceId, ProductId = product.Id, Key = group, FoundAt = now, Revision = 0 };
                    byKey.Add(group, o);
                    byId.Add(o.Id, o);
                    db.Opportunities.Add(o);
                }
                // A new observation of a previously merged item belongs to its destination.
                while (o.MergedInto is { } target)
                {
                    o = await db.Opportunities.SingleAsync(x => x.WorkspaceId == product.WorkspaceId
                        && x.ProductId == product.Id && x.Id == target, ct);
                    byId[o.Id] = o;
                }
                signal = new Signal
                {
                    WorkspaceId = product.WorkspaceId, ProductId = product.Id,
                    SourceId = source.Id, OpportunityId = o.Id, Key = key
                };
                db.Signals.Add(signal);
                source.ItemCount++;
                opportunityId = o.Id;
            }
            signal.Title = row.Title;
            signal.Text = row.Text ?? "";
            signal.Url = row.Url;
            signal.Origin = row.Origin;
            signal.PublishedAt = row.PublishedAt;
            signal.SourceUpdatedAt = row.UpdatedAt;
            signal.ObservedAt = now;
            signal.Deadline = row.Deadline;
            signal.Fingerprint = fingerprint;
            o.Kind = row.Kind ?? kind ?? o.Kind;
            changed.Add(o.Id);
        }
        if (!preview && (source.Kind != "feedback" || created + updated > 0))
        {
            changed.UnionWith(removed);
            await RefreshAffectedAsync(product, source, changed, removed, byId, ct);
            source.LastSuccessAt = now;
            source.Status = errors.Count > 0 ? "partial" : "ready";
            source.Message = errors.Count > 0 ? $"{errors.Count} rows could not be processed." : null;
            source.Revision++;
        }
        return new(created, updated, duplicates, errors, touched, input.Count == 1 ? opportunityId : null);
    }

    private async Task RefreshAffectedAsync(Product product, Source source, HashSet<Guid> changes, HashSet<Guid> removals,
        Dictionary<Guid, Opportunity> items, CancellationToken ct)
    {
        if (changes.Count == 0) return;
        var ids = changes.ToArray();
        var workspaceId = source.WorkspaceId;
        var sources = await db.Sources.Where(s => s.WorkspaceId == workspaceId && s.ProductId == source.ProductId)
            .ToDictionaryAsync(s => s.Id, ct);
        sources[source.Id] = source;
        await db.Signals.Where(s => s.WorkspaceId == workspaceId && s.ProductId == source.ProductId &&
            ids.Contains(s.OpportunityId)).LoadAsync(ct);
        var rows = db.Signals.Local.Where(s => s.WorkspaceId == workspaceId && s.ProductId == source.ProductId)
            .ToLookup(s => s.OpportunityId);
        foreach (var id in changes)
        {
            var o = items[id];
            var children = rows[id].ToList();
            if (removals.Contains(id))
            {
                await PurgeDerivedAsync(o, ct);
                o.Status = children.Count == 0 ? "withdrawn" : "new";
            }
            if (children.Count > 0)
            {
                var oldDeadline = o.Deadline;
                var oldConflict = o.Conflict;
                var oldDisposition = o.Recommendation;
                var oldTitle = o.Title;
                var oldUrl = o.Url;
                var oldText = o.Text;
                var verified = o.VerifiedUrl != null;
                var judged = o.Fit != null;
                ResetVerification(o);
                Rank(o, product, children, sources, changed: true);
                var material = verified || oldDeadline != o.Deadline || oldConflict != o.Conflict
                    || !judged && oldDisposition != o.Recommendation || oldTitle != o.Title || oldUrl != o.Url || oldText != o.Text;
                if (o.Revision > 0 && !removals.Contains(id) && material)
                {
                    if (o.Status is "dismissed" or "withdrawn" or "snoozed")
                    {
                        o.Status = "new";
                        o.SnoozeUntil = null;
                    }
                    Record(o, Guid.Empty, "updated", verified ? "Evidence changed. Recheck the confirmed details."
                        : oldDeadline != o.Deadline ? "The listed deadline changed." : "The source changed.");
                }
            }
            o.UpdatedAt = Now;
            o.Revision++;
        }
    }

    /// <summary>Imports the bundled directory, which needs no network.</summary>
    internal Task ImportDirectoryAsync(Product product, Source source, CancellationToken ct) =>
        IngestAsync(product, source, StarterDirectory.Rows(StarterDirectory.Conferences, Now), [], false, ct);

    /// <summary>Removes a source with its signals, and the opportunities that nothing else supports.</summary>
    internal async Task RemoveAsync(Source source, CancellationToken ct)
    {
        var product = await db.Products.GetAsync(source.WorkspaceId, source.ProductId, ct);
        var signals = await db.Signals.Where(s => s.WorkspaceId == source.WorkspaceId && s.SourceId == source.Id).ToListAsync(ct);
        var ids = signals.Select(s => s.OpportunityId).Distinct().ToArray();
        var items = await db.Opportunities.Where(o => o.WorkspaceId == source.WorkspaceId && o.ProductId == source.ProductId
            && ids.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);
        db.Signals.RemoveRange(signals);
        var changes = ids.ToHashSet();
        await RefreshAffectedAsync(product, source, changes, changes, items, ct);
        db.Sources.Remove(source);
    }
}
