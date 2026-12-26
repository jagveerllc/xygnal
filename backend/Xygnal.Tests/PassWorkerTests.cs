using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xygnal.Application.Discovery;
using Xygnal.Domain.Identity;
using Xygnal.Infrastructure;
using Xygnal.Infrastructure.Discovery;

namespace Xygnal.Tests;

public sealed class PassWorkerTests
{
    [Fact]
    public async Task As_many_pieces_run_side_by_side_as_it_was_told()
    {
        var gate = new Gate(3);
        await using var services = new ServiceCollection().AddLogging().AddSingleton(TimeProvider.System).AddSingleton(gate)
            .AddPass<Waiting>("wait", TimeSpan.FromHours(1), atOnce: 3).BuildServiceProvider();
        var worker = services.GetRequiredService<IHostedService>();
        await worker.StartAsync(default);
        await gate.Full.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await worker.StopAsync(default);
        Assert.Equal(3, gate.Entered);
    }

    [PostgresFact]
    public async Task Passes_at_the_same_time_read_every_source_once()
    {
        await using var pg = await TestDb.PostgresAsync();
        var actor = TestDb.Owner();
        var clock = new FakeClock();
        await using (var db = pg.Open())
        {
            using var app = new XygnalHandlers(db, new TestAuthority(actor), clock);
            db.Workspaces.Add(new Workspace { Id = actor.WorkspaceId, ExternalId = "ws_team" });
            var product = new Product { WorkspaceId = actor.WorkspaceId, Name = "Physics" };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            foreach (var name in new[] { "a", "b", "c", "d", "e", "f" })
                await app.Send(new ConnectSourceCommand(actor, new(product.Id, "feed", name, $"https://example.org/{name}", true)));
        }

        var read = new ConcurrentBag<string>();
        var client = TestSite.Client(request =>
        {
            read.Add(request.RequestUri!.AbsolutePath);
            Thread.Sleep(50);
            return new(HttpStatusCode.NotModified);
        });
        await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            for (var more = true; more;)
            {
                await using var db = pg.Open();
                using var app = new XygnalHandlers(db, new TestAuthority(actor), clock);
                try { more = await app.Create<DiscoveryScheduler>(client).RunOnceAsync(default); }
                catch (DbUpdateConcurrencyException) { /* The worker goes on, too. */ }
            }
        }));

        Assert.Equal(["/a", "/b", "/c", "/d", "/e", "/f"], read.Order());
        await using var after = pg.Open();
        Assert.All(await after.Sources.ToListAsync(), source => Assert.Equal(("ready", (Guid?)null), (source.Status, source.Lease)));
    }

    private sealed class Gate(int size)
    {
        private int entered;
        public TaskCompletionSource Full { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Entered => entered;

        public void Enter()
        {
            if (Interlocked.Increment(ref entered) == size) Full.SetResult();
        }
    }

    private sealed class Waiting(Gate gate) : IPass
    {
        public async Task<bool> RunOnceAsync(CancellationToken ct)
        {
            gate.Enter();
            await Task.Delay(Timeout.Infinite, ct);
            return false;
        }
    }
}
