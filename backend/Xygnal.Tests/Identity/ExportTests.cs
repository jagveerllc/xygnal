using System.IO.Compression;
using System.Net.Http.Json;
using Xygnal.Application.Workspaces;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;
using Xygnal.Domain.Identity;
using static Xygnal.Tests.TestApp;

namespace Xygnal.Tests.Identity;

/// <summary>The copy of a workspace's work that its admins can take along.</summary>
public sealed class ExportTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);

    [PostgresFact]
    public async Task An_admin_gets_everything_of_the_workspace_and_nothing_of_another()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        using var ada = app.SignIn();
        await ReadAsync(await ada.GetAsync(Studio + "/products"));
        await using (var db = database.Open())
        {
            var studio = (await db.Workspaces.SingleAsync()).Id;
            var other = new Workspace { ExternalId = "ws_other", Slug = "other", Name = "Other" };
            db.Workspaces.Add(other);
            foreach (var (workspace, name) in new[] { (studio, "Foxtrot"), (other.Id, "Secret") })
            {
                var owner = await db.Accounts.Select(a => a.Id).SingleAsync();
                var product = new Product { WorkspaceId = workspace, Name = name, Rule = "=1+1", CreatedAt = Day };
                var campaign = new Campaign { WorkspaceId = workspace, ProductId = product.Id, Name = name + " launch", LaunchOn = new(2027, 2, 1) };
                var match = new Opportunity { WorkspaceId = workspace, ProductId = product.Id, Key = "a", Title = name + " question", Text = "How, \"exactly\"?", AllowExport = true, FoundAt = Day };
                var inside = new Opportunity { WorkspaceId = workspace, ProductId = product.Id, Key = "b", Title = name + " feedback", Text = "Private words", FoundAt = Day.AddDays(1) };
                var contact = new Contact { WorkspaceId = workspace, ProductId = product.Id, Name = name + " Grace", Email = "grace@example.org", AddressKey = name, UpdatedAt = Day };
                var action = new WorkItem
                {
                    WorkspaceId = workspace, ProductId = product.Id, OpportunityId = match.Id, CampaignId = campaign.Id, OwnerId = owner, Title = name + " answer",
                    Body = "First line\nSecond line", Status = "completed", DoneAt = Day, Minutes = 20, CreatedAt = Day
                };
                var restricted = new WorkItem
                {
                    WorkspaceId = workspace, ProductId = product.Id, OpportunityId = inside.Id, Title = "Private title",
                    Body = "Private body", Subject = "Private subject", Evidence = "Private evidence", CreatedAt = Day
                };
                db.AddRange(product, campaign, match, inside, contact, action, restricted,
                    new ReviewEvent { WorkspaceId = workspace, OpportunityId = inside.Id, By = owner, At = Day, Decision = "dismiss", Reason = "Private reason" },
                    new ActionMedia { WorkspaceId = workspace, WorkItemId = restricted.Id, Jpeg = [4, 5, 6] });
                db.AddRange(new Source { WorkspaceId = workspace, ProductId = product.Id, Key = "s", Kind = "feed", Name = name + " feed", ProtectedSecret = "never-shown" },
                    new ReviewEvent { WorkspaceId = workspace, OpportunityId = match.Id, By = owner, At = Day, Decision = "qualify", Reason = name + " fits" },
                    new ActionMedia { WorkspaceId = workspace, WorkItemId = action.Id, Jpeg = [1, 2, 3] },
                    new CampaignLink { WorkspaceId = workspace, ProductId = product.Id, CampaignId = campaign.Id, LandingPage = "https://foxtrot.example/", CreatedAt = Day },
                    new ManualOutcome { WorkspaceId = workspace, ProductId = product.Id, ActionId = action.Id, IdempotencyKey = Guid.NewGuid(), ActorId = Guid.NewGuid(), Kind = "sale", Count = 1, RevenueCents = 1250, OccurredAt = Day, CreatedAt = Day },
                    new ManualOutcome { WorkspaceId = workspace, ProductId = product.Id, ActionId = action.Id, IdempotencyKey = Guid.NewGuid(), ActorId = owner, Kind = "reply", Count = 9, OccurredAt = Day, CreatedAt = Day, ReplacedAt = Day },
                    new ProductEvent { WorkspaceId = workspace, ProductId = product.Id, EventId = Guid.NewGuid(), Kind = "sale", AmountCents = 900, OccurredAt = Day },
                    new JourneyEntry { WorkspaceId = workspace, ProductId = product.Id, ContactId = contact.Id, ActorId = owner, At = Day, Kind = "note", Detail = name + " met at a fair" });
            }
            await db.SaveChangesAsync();
        }

        using var response = await ada.GetAsync(Studio + "/export");
        Assert.Equal((200, "application/zip"), ((int)response.StatusCode, response.Content.Headers.ContentType?.MediaType));
        Assert.Equal($"studio-{DateTime.UtcNow:yyyy-MM-dd}.zip", response.Content.Headers.ContentDisposition?.FileName);
        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync());
        var files = zip.Entries.Where(e => !e.FullName.StartsWith("pictures/", StringComparison.Ordinal)).ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open());
            return reader.ReadToEnd();
        });
        Assert.Equal(["README.txt", "actions.csv", "campaigns.csv", "contact-history.csv", "contacts.csv", "events.csv", "links.csv", "matches.csv",
            "products.csv", "results.csv", "reviews.csv", "sources.csv"], files.Keys.Order(StringComparer.Ordinal));
        Assert.All(files.Keys.Where(name => name != "README.txt"), name => Assert.Contains(name, files["README.txt"]));
        Assert.All(files.Values, text => Assert.DoesNotContain("Secret", text));
        Assert.All(files.Values, text => Assert.DoesNotContain("never-shown", text));
        Assert.Contains(",Foxtrot,", files["products.csv"]);
        Assert.Contains(",'=1+1,", files["products.csv"]);
        Assert.Contains(",Foxtrot question,\"How, \"\"exactly\"\"?\",", files["matches.csv"]);
        Assert.Equal(3, files["matches.csv"].Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.DoesNotContain("feedback", files["matches.csv"]);
        Assert.All(files.Values, text => Assert.DoesNotContain("Private ", text));
        Assert.Contains(",Ada,dismiss,", files["reviews.csv"]);
        Assert.Equal(3, files["actions.csv"].Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains(",2026-12-01T09:30:00Z,Ada,qualify,Foxtrot fits", files["reviews.csv"]);
        Assert.Contains(",Foxtrot answer,,\"First line\nSecond line\",manual,", files["actions.csv"]);
        Assert.Contains(",sale,1,0,0,12.5,,Someone who left,", files["results.csv"]);
        Assert.DoesNotContain("reply", files["results.csv"]);
        Assert.Contains(",Foxtrot Grace,grace@example.org,", files["contacts.csv"]);
        Assert.Contains(",note,Foxtrot met at a fair,Ada", files["contact-history.csv"]);
        var picture = Assert.Single(zip.Entries, e => e.FullName.StartsWith("pictures/", StringComparison.Ordinal));
        Assert.Contains(picture.Name[..^4], files["actions.csv"]);
        Assert.Equal(3, picture.Length);
    }

    [Fact]
    public async Task No_other_user_of_the_machine_can_read_the_file_while_it_is_there()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var db = TestDb.Create();
        using var app = new XygnalHandlers(db);
        await using var file = Assert.IsType<FileStream>(await app.Send(new ExportWorkspaceQuery(TestDb.Owner())));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file.SafeFileHandle));
        var path = file.Name;
        await file.DisposeAsync();
        Assert.False(File.Exists(path));
    }

    [PostgresFact]
    public async Task Only_admins_who_are_signed_in_can_take_it_along()
    {
        await using var database = await TestDb.PostgresAsync();
        await using var app = new TestApp(database);
        var (key, _, _) = await app.CreateKeyAsync("read", "triage", "drafts", "outcomes");
        using (key) await RefusedAsync(await key.GetAsync(Studio + "/export"), 403, "insufficient-scope");
        app.Accounts.Workspaces = [TestAccounts.Workspace(role: "member", revision: 8)];
        using var member = app.SignIn();
        await RefusedAsync(await member.GetAsync(Studio + "/export"), 403, "forbidden");
    }
}
