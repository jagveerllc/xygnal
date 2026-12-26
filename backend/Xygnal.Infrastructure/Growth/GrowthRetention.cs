using Jagveer.Platform.Runtime.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xygnal.Application.Growth;

namespace Xygnal.Infrastructure.Growth;

/// <summary>
/// Deletes contacts and product events after the operator's retention periods, when they are set, and the app's own
/// records once nothing reads them anymore. Contacts go by the same erasure rules as in the app.
/// </summary>
public sealed class GrowthRetention(IServiceScopeFactory scopes, TimeProvider clock, ILogger<GrowthRetention> logger,
    IOptions<GrowthOptions> options) : BackgroundService
{
    private readonly FailedTries tries = new(clock, logger);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10), clock);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<XygnalDbContext>();
                await PruneAsync(db, clock.GetUtcNow(), settings, stoppingToken);
                tries.Worked("delete old records");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { tries.Failed("delete old records", ex); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal static async Task PruneAsync(XygnalDbContext db, DateTimeOffset now, GrowthOptions settings, CancellationToken ct)
    {
        if (settings.ContactRetentionDays > 0)
        {
            var cutoff = now.AddDays(-settings.ContactRetentionDays);
            var stale = await db.Contacts.Where(c => c.UpdatedAt < cutoff).OrderBy(c => c.UpdatedAt).Take(50)
                .Select(c => new { c.WorkspaceId, c.Id }).ToListAsync(ct);
            // Each on its own, like any other change in its workspace, so that one that somebody changes now doesn't keep the others.
            foreach (var row in stale)
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.BeginWorkspaceWriteAsync(row.WorkspaceId, ct);
                if (await db.Contacts.SingleOrDefaultAsync(c => c.WorkspaceId == row.WorkspaceId && c.Id == row.Id && c.UpdatedAt < cutoff, ct)
                    is not { } contact) continue;
                await ContactConsent.EraseAsync(db, contact, now, ct);
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateConcurrencyException) { continue; }
                if (tx != null) await tx.CommitAsync(ct);
            }
            db.ChangeTracker.Clear();
        }
        if (settings.EventRetentionDays > 0)
        {
            var cutoff = now.AddDays(-settings.EventRetentionDays);
            db.ProductEvents.RemoveRange(await db.ProductEvents.Where(e => e.OccurredAt < cutoff)
                .OrderBy(e => e.OccurredAt).Take(1000).ToListAsync(ct));
        }
        // A retry comes within minutes, and a provider's repeated notice within days.
        var (month, quarter) = (now.AddDays(-30), now.AddDays(-90));
        await DropAsync(db.WriteReceipts.Where(r => r.At < month).OrderBy(r => r.At));
        await DropAsync(db.DeliveryEvents.Where(e => e.At < quarter).OrderBy(e => e.At));
        await DropAsync(db.AiRequests.Where(r => r.At < month).OrderBy(r => r.At));
        var day = DateOnly.FromDateTime(month.UtcDateTime);
        await DropAsync(db.PostJudgementDays.Where(d => d.Day < day).OrderBy(d => d.Day));
        await db.SaveChangesAsync(ct);

        async Task DropAsync<T>(IOrderedQueryable<T> rows) where T : class =>
            db.RemoveRange(await rows.Take(1000).ToListAsync(ct));
    }
}
