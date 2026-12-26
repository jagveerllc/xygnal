using Xygnal.Domain.Identity;

namespace Xygnal.Tests;

public sealed class WriteGuardTests
{
    [PostgresFact]
    public async Task An_aborted_write_leaves_neither_a_product_nor_a_receipt_and_can_be_retried()
    {
        await using var fixture = await TestDb.PostgresAsync();
        var actor = TestDb.Owner();
        var key = Guid.NewGuid();
        var ct = CancellationToken.None;
        var draft = new { title = "First draft" };
        await using (var first = fixture.Open())
        {
            first.Workspaces.Add(new Workspace { Id = actor.WorkspaceId, ExternalId = "ws_team" });
            await first.SaveChangesAsync(ct);
            var guard = new WriteGuard(first, actor, TimeProvider.System);
            await Assert.ThrowsAsync<RuleException>(() => guard.RunAsync(key, draft, async () =>
            {
                first.Products.Add(new Product { WorkspaceId = actor.WorkspaceId, Name = "Draft" });
                await first.SaveChangesAsync(ct);
                throw new RuleException(409, "Operation aborted.");
            }, ct));
        }

        await using var retry = fixture.Open();
        Assert.Empty(await retry.Products.ToListAsync(ct));
        Assert.Empty(await retry.WriteReceipts.ToListAsync(ct));
        var writer = new WriteGuard(retry, actor, TimeProvider.System);
        var attempts = 0;
        Task<object?> Write()
        {
            attempts++;
            retry.Products.Add(new Product { WorkspaceId = actor.WorkspaceId, Name = "Draft" });
            return Task.FromResult<object?>("created");
        }
        await writer.RunAsync(key, draft, Write, ct);
        await writer.RunAsync(key, draft, Write, ct);
        var conflict = await Assert.ThrowsAsync<RuleException>(() => writer.RunAsync(key, new { title = "Revised" }, Write, ct));
        Assert.Equal(409, conflict.Status);
        Assert.Equal(1, attempts);
        Assert.Single(await retry.Products.ToListAsync(ct));
        Assert.Single(await retry.WriteReceipts.ToListAsync(ct));

        // Sent again before the first answer: one of them writes.
        var twice = Guid.NewGuid();
        await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var db = fixture.Open();
            await new WriteGuard(db, actor, TimeProvider.System).RunAsync(twice, draft, async () =>
            {
                db.Products.Add(new Product { WorkspaceId = actor.WorkspaceId, Name = "Twice" });
                await db.SaveChangesAsync(ct);
                return "created";
            }, ct);
        }));
        Assert.Equal(1, await retry.Products.CountAsync(p => p.Name == "Twice", ct));
    }
}
