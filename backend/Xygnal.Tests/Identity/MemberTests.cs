using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Identity;
using static Xygnal.Tests.TestApp;

namespace Xygnal.Tests.Identity;

/// <summary>What people of one workspace give each other, and each person's calendar.</summary>
public sealed class MemberTests
{
    private const string Deadline = "2099-03-14";

    private static async Task<Guid> JoinAsync(PostgresFixture database, string name, string role)
    {
        await using var db = database.Open();
        var person = new Account { Sub = name.ToLowerInvariant(), Name = name };
        db.Accounts.Add(person);
        db.Memberships.Add(new Membership { WorkspaceId = (await db.Workspaces.SingleAsync()).Id, UserId = person.Id, Role = role });
        await db.SaveChangesAsync();
        return person.Id;
    }

    /// <summary>A product with one match, "Call for talks; spring, 2099".</summary>
    private static async Task<(string Product, JsonElement Match)> SeedAsync(HttpClient ada)
    {
        var product = (await ReadAsync(await ada.PostAsJsonAsync(Studio + "/products", new
        {
            name = "Foxtrot", audience = "Teachers", problem = "Reports take too long", goal = "Create a report", website = "https://foxtrot.example"
        }))).GetProperty("id").GetString()!;
        await ReadAsync(await ada.PostAsJsonAsync(Studio + "/imports", new
        {
            productId = product, format = "manual", preview = false, title = "Call for talks; spring, 2099",
            url = "https://conference.example/talks", text = "Teachers present how they write reports.", deadline = Deadline
        }));
        var matches = await ReadAsync(await ada.GetAsync(Studio + "/opportunities"));
        return (product, Assert.Single(matches.GetProperty("items").EnumerateArray()));
    }

    private static Task<HttpResponseMessage> DecideAsync(HttpClient client, JsonElement match, string decision, Guid? ownerId = null) =>
        client.PostAsJsonAsync($"{Studio}/opportunities/{match.GetProperty("id").GetString()}/review",
            new { revision = match.GetProperty("revision").GetInt32(), decision, ownerId });

    [PostgresFact]
    public async Task A_new_owner_is_told_by_email_and_must_be_able_to_do_it()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        var (product, match) = await SeedAsync(ada);
        var ben = await JoinAsync(database, "Ben", "Member");
        var vic = await JoinAsync(database, "Vic", "Viewer");

        var members = (await ReadAsync(await ada.GetAsync(Studio + "/members"))).EnumerateArray().ToArray();
        Assert.Equal(["Ada True True", "Ben False False"], members.Select(m =>
            $"{m.GetProperty("name").GetString()} {m.GetProperty("me").GetBoolean()} {m.GetProperty("admin").GetBoolean()}"));
        var me = members[0].GetProperty("id").GetGuid();

        foreach (var other in new[] { vic, Guid.NewGuid() })
            await RefusedAsync(await DecideAsync(ada, match, "assign", other), 400, "invalid-request");
        match = await ReadAsync(await DecideAsync(ada, match, "assign", me));
        Assert.Empty(app.Accounts.Emails);
        match = await ReadAsync(await DecideAsync(ada, match, "assign", ben));
        Assert.Equal(ben, match.GetProperty("ownerId").GetGuid());
        var email = Assert.Single(app.Accounts.Emails);
        Assert.Equal(("ben", "activity", "Ada assigned you the match “Call for talks; spring, 2099”"),
            (email.GetProperty("accountSub").GetString(), email.GetProperty("kind").GetString(), email.GetProperty("subject").GetString()));
        Assert.Equal("https://xygnal.example.org/w/studio/explore?id=" + match.GetProperty("id").GetString(),
            email.GetProperty("action").GetProperty("url").GetString());

        // Only admins see contacts. The email doesn't say who it is.
        var contact = new { productId = product, name = "Grace", email = "grace@example.org", source = "Conference", ownerId = ben };
        await RefusedAsync(await ada.PostAsJsonAsync(Studio + "/contacts", contact), 400, "invalid-request");
        var cleo = await JoinAsync(database, "Cleo", "Admin");
        await ReadAsync(await ada.PostAsJsonAsync(Studio + "/contacts", contact with { ownerId = cleo }));
        Assert.Equal("Ada assigned you a contact", app.Accounts.Emails[1].GetProperty("subject").GetString());
        Assert.DoesNotContain("Grace", app.Accounts.Emails[1].GetRawText());

        // An action starts with the title of its match, which stays inside when its source is for internal use.
        async Task<string> ActionEmailAsync(string title)
        {
            await ReadAsync(await ada.PostAsJsonAsync(Studio + "/actions",
                new { productId = product, opportunityId = match.GetProperty("id").GetString(), title, ownerId = ben }));
            return app.Accounts.Emails[^1].GetRawText();
        }
        match = await ReadAsync(await DecideAsync(ada, match, "qualify"));
        Assert.Contains("Call for talks: propose one", await ActionEmailAsync("Call for talks: propose one"));
        await using (var db = database.Open())
            await db.Opportunities.ExecuteUpdateAsync(update => update.SetProperty(o => o.AllowExport, false));
        var hidden = await ActionEmailAsync("Call for talks: ask when it opens");
        Assert.Contains("Ada assigned you an action for a match from a source for internal use", hidden);
        Assert.DoesNotContain("Call for talks", hidden);

        // Without Accounts nobody is told, and the owner changes all the same.
        app.Accounts.Away = true;
        Assert.Equal(cleo, (await ReadAsync(await DecideAsync(ada, match, "assign", cleo))).GetProperty("ownerId").GetGuid());
        Assert.Equal(4, app.Accounts.Emails.Count);
    }

    [PostgresFact]
    public async Task A_calendar_address_shows_a_persons_dates_until_it_is_replaced()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        using var calendar = app.CreateClient();
        var (product, match) = await SeedAsync(ada);
        var ben = await JoinAsync(database, "Ben", "Member");
        foreach (var (title, ownerId, done) in new (string, Guid?, bool)[] { ("Write the talk", null, false), ("Ben's task", ben, false), ("Finished", null, true) })
        {
            var action = await ReadAsync(await ada.PostAsJsonAsync(Studio + "/actions", new { productId = product, title, ownerId, dueAt = "2099-02-01T09:30:00Z" }));
            if (done)
                await using (var db = database.Open())
                    await db.WorkItems.Where(w => w.Id == action.GetProperty("id").GetGuid())
                        .ExecuteUpdateAsync(set => set.SetProperty(w => w.Status, "completed"));
        }
        await using (var db = database.Open())
        {
            db.WorkItems.Add(new()
            {
                WorkspaceId = (await db.Workspaces.SingleAsync()).Id, ProductId = Guid.Parse(product), Title = "Thank Grace", Channel = "resend",
                DueAt = new(2099, 2, 2, 9, 30, 0, TimeSpan.Zero), OpenKey = "grace"
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal(JsonValueKind.Null, (await ReadAsync(await ada.GetAsync(Studio + "/calendar"))).ValueKind);
        var first = (await ReadAsync(await ada.PostAsync(Studio + "/calendar", null))).GetProperty("url").GetString()!;
        Assert.False((await ReadAsync(await ada.GetAsync(Studio + "/calendar"))).TryGetProperty("url", out var again) && again.ValueKind != JsonValueKind.Null);
        async Task<string> ReadCalendarAsync(string url)
        {
            using var response = await calendar.GetAsync(new Uri(url).AbsolutePath);
            Assert.Equal((HttpStatusCode.OK, "text/calendar"), (response.StatusCode, response.Content.Headers.ContentType?.MediaType));
            return await response.Content.ReadAsStringAsync();
        }

        // The match isn't kept yet.
        Assert.DoesNotContain("Call for talks", await ReadCalendarAsync(first));
        await ReadAsync(await DecideAsync(ada, match, "qualify"));
        var text = await ReadCalendarAsync(first);
        Assert.Contains("DTSTART;VALUE=DATE:20990314\r\nSUMMARY:Deadline: Call for talks\\; spring\\, 2099\r\n", text);
        Assert.Contains("DTSTART:20990201T093000Z\r\nSUMMARY:Write the talk\r\n", text);
        Assert.Contains("DTSTART:20990202T093000Z\r\nSUMMARY:An action for a contact\r\n", text);
        Assert.Equal(3, text.Split("BEGIN:VEVENT").Length - 1);
        Assert.All(text.Split("\r\n"), line => Assert.True(line.Length <= 75, line));

        await using (var db = database.Open())
        {
            // An action starts with the title of its match.
            await db.WorkItems.Where(w => w.Title == "Write the talk").ExecuteUpdateAsync(update => update
                .SetProperty(w => w.Title, "Call for talks").SetProperty(w => w.OpportunityId, match.GetProperty("id").GetGuid()));
            await db.Opportunities.ExecuteUpdateAsync(update => update.SetProperty(o => o.AllowExport, false));
        }
        var hidden = await ReadCalendarAsync(first);
        Assert.DoesNotContain("Call for talks", hidden);
        Assert.Contains("SUMMARY:Deadline: a match from a source for internal use\r\n", hidden);
        Assert.Contains("SUMMARY:An action for a match from a source for internal use\r\n", hidden);

        var second = (await ReadAsync(await ada.PostAsync(Studio + "/calendar", null))).GetProperty("url").GetString()!;
        Assert.Equal(HttpStatusCode.NotFound, (await calendar.GetAsync(new Uri(first).AbsolutePath)).StatusCode);
        await ReadCalendarAsync(second);
        await using (var db = database.Open()) await db.Memberships.Where(m => m.UserId != ben).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await calendar.GetAsync(new Uri(second).AbsolutePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await calendar.GetAsync("/api/calendar/anything.ics")).StatusCode);
    }
}
