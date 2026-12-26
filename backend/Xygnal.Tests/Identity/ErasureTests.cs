using System.Net;
using Jagveer.Platform.Runtime.OutsideAccounts;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;
using Xygnal.Domain.Identity;
using Xygnal.Infrastructure.Identity;
using static Xygnal.Tests.TestApp;

namespace Xygnal.Tests.Identity;

/// <summary>What goes when a person or a Team is deleted in Accounts, and what can't bring it back.</summary>
public sealed class ErasureTests
{
    [PostgresFact]
    public async Task A_deleted_persons_own_records_go_and_their_Teams_keep_theirs()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        app.Accounts.Workspaces = [TestAccounts.Workspace(), TestAccounts.Workspace("owner", id: "ws_ada", slug: "ada", kind: "personal")];
        var (key, _, _) = await app.CreateKeyAsync();
        using var _ = key;
        using var ada = app.SignIn();
        var accounts = app.Services.GetRequiredService<IOutsideAccounts>();
        await using (var db = database.Open())
        {
            var person = await db.Accounts.SingleAsync();
            var team = await db.Workspaces.SingleAsync(w => w.ExternalId == "ws_team");
            var personal = await db.Workspaces.SingleAsync(w => w.ExternalId == "ws_ada");
            Assert.Equal(person.Id, personal.PersonalOwnerId);
            var product = new Product { WorkspaceId = team.Id, Name = "Physics" };
            db.AddRange(product, new Product { WorkspaceId = personal.Id, Name = "Private" },
                new Source { WorkspaceId = team.Id, ProductId = product.Id, AuthorId = person.Id, Status = "ready", ProtectedSecret = "secret", NextRunAt = DateTimeOffset.UtcNow },
                new ChannelGrant { WorkspaceId = team.Id, ProductId = product.Id, CreatedBy = person.Id, CanPublish = true });
            await db.SaveChangesAsync();
            var channel = await db.ChannelGrants.SingleAsync();
            await accounts.ConnectAsync(new NewOutsideAccount(channel.Id, "caxadia", new OutsideProfile("1", "@physics"), person.Id) { Key = "secret" }, default);
            db.Add(new DeletedAccount { Subject = "ada", EventId = 5 });
            await db.SaveChangesAsync();
            await new AccountEraser(db, accounts, TimeProvider.System).EraseAsync("ada", default);
            await new AccountEraser(db, accounts, TimeProvider.System).EraseAsync("ada", default);
        }

        await using (var db = database.Open())
        {
            Assert.Empty(await db.Accounts.ToListAsync());
            Assert.Empty(await db.Memberships.ToListAsync());
            Assert.Equal("ws_team", (await db.Workspaces.SingleAsync()).ExternalId);
            Assert.Equal("Physics", (await db.Products.SingleAsync()).Name);
            var source = await db.Sources.SingleAsync();
            Assert.Equal(("paused", null, null, 2), (source.Status, source.ProtectedSecret, source.NextRunAt, source.Revision));
            var grant = await db.ChannelGrants.SingleAsync();
            Assert.False(grant.CanPublish);
            Assert.NotNull(grant.RevokedAt);
            Assert.Empty(await db.OutsideAccounts.ToListAsync());
        }
        // Their token lives a few minutes longer.
        await RefusedAsync(await ada.GetAsync("/api/workspaces"), 403, "account-deleted");
        await RefusedAsync(await key.GetAsync(Studio + "/products"), 403, "account-deleted");
    }

    [PostgresFact]
    public async Task A_request_that_was_waiting_doesnt_bring_a_deleted_person_back()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        await using var db = database.Open();
        Task<HttpResponseMessage> waiting;
        await using (var deletion = await db.BeginIdentityWriteAsync(default))
        {
            waiting = ada.GetAsync("/api/workspaces");
            Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(1000)));
            db.Add(new DeletedAccount { Subject = "ada", EventId = 5 });
            await db.SaveChangesAsync();
            await deletion.CommitAsync();
        }
        await RefusedAsync(await waiting, 403, "account-deleted");
        Assert.Empty(await db.Accounts.ToListAsync());
    }

    [PostgresFact]
    public async Task A_deleted_Team_comes_back_only_when_Accounts_restores_it()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        await ReadAsync(await ada.GetAsync("/api/workspaces"));
        await using var db = database.Open();
        db.Add(new Product { WorkspaceId = (await db.Workspaces.SingleAsync()).Id, Name = "Physics" });
        db.Add(new Workspace { ExternalId = "ws_ada", PersonalOwnerId = (await db.Accounts.SingleAsync()).Id });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var teams = new TeamEraser(db, app.Services.GetRequiredService<IOutsideAccounts>(), TimeProvider.System);
        Assert.Equal(["ws_team"], await teams.ListAsync(null, 10, default));
        Assert.Empty(await teams.ListAsync("ws_team", 10, default));
        await teams.EraseAsync("ws_team", 9, default);
        await teams.EraseAsync("ws_team", 9, default);
        Assert.Empty(await teams.ListAsync(null, 10, default));
        Assert.Empty(await db.Products.ToListAsync());

        async Task<HttpStatusCode> OpenAsync(int revision)
        {
            app.Accounts.Workspaces = [TestAccounts.Workspace(revision: revision)];
            using var client = app.SignIn();
            return (await client.GetAsync(Studio + "/products")).StatusCode;
        }
        Assert.Equal(HttpStatusCode.NotFound, (await ada.GetAsync(Studio + "/products")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(8));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(9));
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(10));
    }
}
