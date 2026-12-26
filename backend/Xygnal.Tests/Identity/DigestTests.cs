using System.Net.Http.Json;
using System.Text.Json;
using Jagveer.Platform.Contracts.Accounts;
using Jagveer.Platform.Runtime.Email;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Application.Members;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Identity;
using static Xygnal.Tests.TestApp;

namespace Xygnal.Tests.Identity;

/// <summary>The summary that people can ask for in Accounts. The shared packages decide when, and send it.</summary>
public sealed class DigestTests
{
    private static async Task<Digest?> WriteAsync(TestApp app, string sub, DateTimeOffset to, DigestPeriod period = DigestPeriod.Weekly)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await ActivatorUtilities.CreateInstance<DigestWriter>(scope.ServiceProvider)
            .WriteAsync(sub, new(period, to.AddDays(period == DigestPeriod.Daily ? -1 : -7), to), default);
    }

    [PostgresFact]
    public async Task A_summary_has_what_is_new_and_due_for_that_person()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        var product = (await ReadAsync(await ada.PostAsJsonAsync(Studio + "/products", new
        {
            name = "Foxtrot", audience = "Teachers", problem = "Reports take too long", goal = "Create a report", website = "https://foxtrot.example"
        }))).GetProperty("id").GetGuid();
        async Task ImportAsync(string title, string? deadline = null) => await ReadAsync(await ada.PostAsJsonAsync(Studio + "/imports", new
        {
            productId = product, format = "manual", preview = false, title, url = "https://conference.example/" + title.Length,
            text = "How do teachers write reports that don't take too long?", deadline
        }));
        await ImportAsync("Who has a template for school reports?");

        var to = DateTimeOffset.UtcNow.AddMinutes(1);
        var soon = to.AddDays(2);
        var first = await WriteAsync(app, "ada", to);
        Assert.Equal("This week in Xygnal: 1 new match", first!.Subject);
        var match = Assert.Single(first.Items);
        Assert.Equal("Who has a template for school reports?", match.Title);
        Assert.StartsWith("New match · Foxtrot\n", match.Text);
        Assert.StartsWith("https://xygnal.example.org/w/studio/explore?id=", match.Url);
        Assert.Equal("https://xygnal.example.org/w/studio/today", first.Action!.Url);
        // It was new this week, and only for the people here.
        Assert.Null(await WriteAsync(app, "ada", to.AddDays(-7)));
        Assert.Null(await WriteAsync(app, "ada", to.AddDays(8)));
        Assert.Null(await WriteAsync(app, "nobody", to));

        await ImportAsync("Call for talks on reports", soon.ToString("yyyy-MM-dd"));
        await using (var db = database.Open())
        {
            var workspace = await db.Workspaces.SingleAsync();
            var ben = new Account { Sub = "ben", Name = "Ben" };
            db.AddRange(ben, new Membership { WorkspaceId = workspace.Id, UserId = ben.Id, Role = "Member" });
            db.WorkItems.AddRange(
                new() { WorkspaceId = workspace.Id, ProductId = product, Title = "Ben's task", OwnerId = ben.Id, DueAt = to.AddDays(-2), OpenKey = "1" },
                new() { WorkspaceId = workspace.Id, ProductId = product, Title = "Anyone's task", DueAt = to.AddDays(3), OpenKey = "2" },
                new() { WorkspaceId = workspace.Id, ProductId = product, Title = "Next month", DueAt = to.AddDays(30), OpenKey = "3" },
                new() { WorkspaceId = workspace.Id, ProductId = product, Title = "Finished", DueAt = to.AddDays(3), Status = "completed" },
                new() { WorkspaceId = workspace.Id, ProductId = product, Title = "Thank Grace", DueAt = to.AddDays(4), Channel = "resend", OpenKey = "4" });
            db.Contacts.Add(new() { WorkspaceId = workspace.Id, ProductId = product, Name = "Grace", Source = "Conference", Stage = "interested", FollowUpAt = to.AddDays(1), AddressKey = "grace" });
            db.Sources.AddRange(
                new Source { WorkspaceId = workspace.Id, ProductId = product, Key = "1", Kind = "feed", Name = "School news", Status = "failed", LastSuccessAt = to.AddDays(-4) },
                new Source { WorkspaceId = workspace.Id, ProductId = product, Key = "2", Kind = "feed", Name = "Only since today", Status = "failed", LastSuccessAt = to.AddDays(-1) },
                new Source { WorkspaceId = workspace.Id, ProductId = product, Key = "3", Kind = "feed", Name = "Said last week", Status = "failed", LastSuccessAt = to.AddDays(-20) });
            await db.SaveChangesAsync();
        }

        var admin = await WriteAsync(app, "ada", to);
        Assert.Equal("This week in Xygnal: 1 new match, 4 things due, 1 source stopped", admin!.Subject);
        Assert.Equal(
        [
            "Call for talks on reports", "Anyone's task", "An action for a contact", "Follow up with 1 person",
            "Who has a template for school reports?", "School news stopped working"
        ], admin.Items.Select(i => i.Title));
        Assert.Equal($"Due {soon:d MMMM} · Foxtrot", admin.Items[0].Text);
        Assert.DoesNotContain("Grace", JsonSerializer.Serialize(admin));

        // Contacts and sources are the admins'. A daily summary looks one day ahead.
        var member = await WriteAsync(app, "ben", to);
        Assert.Equal("This week in Xygnal: 1 new match, 3 things due", member!.Subject);
        Assert.Equal(["Ben's task", "Call for talks on reports", "Anyone's task", "Who has a template for school reports?"], member.Items.Select(i => i.Title));
        Assert.StartsWith("Was due ", member.Items[0].Text);
        Assert.Equal("Today in Xygnal: 2 new matches", (await WriteAsync(app, "ben", to, DigestPeriod.Daily))!.Subject);
        await using var restricted = database.Open();
        await restricted.Opportunities.ExecuteUpdateAsync(update => update.SetProperty(o => o.AllowExport, false)
            .SetProperty(o => o.Reason, "Internal explanation"));
        // An action starts with the title of its match.
        var talk = await restricted.Opportunities.Where(o => o.Title == "Call for talks on reports").Select(o => o.Id).SingleAsync();
        await restricted.WorkItems.Where(w => w.Title == "Anyone's task")
            .ExecuteUpdateAsync(update => update.SetProperty(w => w.Title, "Call for talks on reports").SetProperty(w => w.OpportunityId, talk));
        var redacted = JsonSerializer.Serialize(await WriteAsync(app, "ben", to));
        Assert.Contains($"\"Match {TeamNews.Internal}\"", redacted);
        Assert.Contains($"\"An action for a match {TeamNews.Internal}\"", redacted);
        Assert.DoesNotContain("Call for talks", redacted);
        Assert.DoesNotContain("Who has a template", redacted);
        Assert.DoesNotContain("Internal explanation", redacted);
    }
}
