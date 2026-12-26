using System.IO.Compression;
using Jagveer.Platform.Contracts.Formats;
using Xygnal.Application.Actions;
using Xygnal.Application.Discovery;

namespace Xygnal.Application.Workspaces;

/// <summary>
/// A copy of what the workspace holds, for an admin: a ZIP with a CSV file for each kind of record. It is complete before
/// it is answered, so what goes wrong is an ordinary problem and not half a file.
/// </summary>
public sealed record ExportWorkspaceQuery(Actor Actor) : IRequest<Stream>;

public sealed class ExportWorkspaceQueryHandler(IXygnalDbContext db, OpportunityAccess matches, TimeProvider clock)
    : IRequestHandler<ExportWorkspaceQuery, Stream>
{
    private const string Readme = """
        What this workspace holds.

        products.csv         Products with their descriptions
        sources.csv          Where matches come from
        matches.csv          Matches with what was decided about them. Title, text and link are empty for sources that
                             only allow internal use.
        reviews.csv          Each decision, with the reason left out for internal matches
        actions.csv          Actions and drafts, without text or pictures for internal matches
        pictures/            The pictures of actions, named after the action's ID
        campaigns.csv        Campaigns
        links.csv            Campaign links
        results.csv          Results that people entered. Corrected and removed ones are left out.
        events.csv           Events that the products reported
        contacts.csv         Contacts
        contact-history.csv  What happened with each contact

        The files refer to each other by ID. Times are in UTC. Text that a spreadsheet would run as a formula starts with
        an apostrophe. Connected accounts, API keys, keys for events, saved filters and the settings for news are not in
        this copy.
        """;

    public async Task<Stream> Handle(ExportWorkspaceQuery request, CancellationToken ct)
    {
        var actor = request.Actor;
        Rules.Require(actor.IsAdmin && !actor.IsDelegated, "Sign in as a workspace admin to export its work.");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
        };
        // It has the workspace's contacts in it, so no other user of the machine may read it.
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var file = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), options);
        try
        {
            await WriteAsync(file, actor, ct);
            file.Position = 0;
            return file;
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }
    }

    private async Task WriteAsync(Stream file, Actor actor, CancellationToken ct)
    {
        var workspace = actor.WorkspaceId;
        var people = await (from member in db.Memberships
                            join account in db.Accounts on member.UserId equals account.Id
                            where member.WorkspaceId == workspace
                            select new { account.Id, account.Name }).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        string? Name(Guid? id) => id == null ? null : people.GetValueOrDefault(id.Value, "Someone who left");

        await using var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true);
        await using (var readme = new StreamWriter(zip.CreateEntry("README.txt").Open())) await readme.WriteAsync(Readme);
        await AddAsync(zip, "products", db.Products.Where(p => p.WorkspaceId == workspace).OrderBy(p => p.CreatedAt).ThenBy(p => p.Id), ct,
            ("ID", p => p.Id), ("Name", p => p.Name), ("Website", p => p.Url), ("Audience", p => p.Audience), ("Problem", p => p.Problem),
            ("Goal", p => p.Goal), ("Exclusions", p => p.Exclusions), ("Good match", p => p.Rule), ("Facts for drafts", p => p.Kit),
            ("Sample", p => p.IsSample), ("Added", p => p.CreatedAt));
        await AddAsync(zip, "sources", db.Sources.Where(s => s.WorkspaceId == workspace).OrderBy(s => s.AuthorizedAt).ThenBy(s => s.Id), ct,
            ("ID", s => s.Id), ("Product", s => s.ProductId), ("Kind", s => s.Kind), ("Name", s => s.Name), ("Address", s => s.Url),
            ("Status", s => s.Status), ("Internal use only", s => !s.AllowExport), ("Permission until", s => s.ExpiresAt),
            ("Hours between refreshes", s => s.IntervalHours));
        var found = matches.Visible(actor);
        await AddAsync(zip, "matches", found.OrderBy(o => o.FoundAt).ThenBy(o => o.Id), ct,
            ("ID", o => o.Id), ("Product", o => o.ProductId), ("Kind", o => o.Kind ?? "post"), ("Title", o => o.AllowExport ? o.Title : null),
            ("Text", o => o.AllowExport ? o.Text : null), ("Link", o => o.AllowExport ? o.VerifiedUrl ?? o.Url : null),
            ("Deadline", o => o.VerifiedDeadline ?? o.Deadline), ("Time zone", o => o.TimeZone), ("Score", o => o.Score),
            ("Status", o => o.Status), ("Snoozed until", o => o.SnoozeUntil), ("Owner", o => Name(o.OwnerId)), ("Found", o => o.FoundAt),
            ("Changed", o => o.UpdatedAt));
        var internalMatches = ActionAccess.InternalMatches(db, workspace);
        await AddAsync(zip, "reviews", db.Reviews.Where(r => r.WorkspaceId == workspace && found.Any(o => o.Id == r.OpportunityId))
                .OrderBy(r => r.At).ThenBy(r => r.Id)
                .Select(r => new { r.OpportunityId, r.At, r.By, r.Decision, Reason = internalMatches.Contains(r.OpportunityId) ? null : r.Reason }), ct,
            ("Match", r => r.OpportunityId), ("Time", r => r.At), ("Person", r => Name(r.By)), ("Decision", r => r.Decision), ("Reason", r => r.Reason));
        var actions = ActionAccess.Visible(db, actor, clock.GetUtcNow());
        var records = from w in actions
                      let hide = w.OpportunityId != null && internalMatches.Contains(w.OpportunityId.Value)
                      orderby w.CreatedAt, w.Id
                      select new
                      {
                          w.Id, w.ProductId, w.OpportunityId, w.CampaignId, w.ContactId, w.Channel, w.Status, w.OwnerId,
                          w.DueAt, w.DoneAt, w.Minutes, w.Cost, w.Currency, w.CreatedAt, w.UpdatedAt,
                          Title = hide ? null : w.Title, Subject = hide ? null : w.Subject, Body = hide ? null : w.Body,
                          Destination = hide ? null : w.Destination, AltText = hide ? null : w.AltText,
                          Problem = hide ? null : w.Problem, Evidence = hide ? null : w.Evidence
                      };
        await AddAsync(zip, "actions", records, ct,
            ("ID", w => w.Id), ("Product", w => w.ProductId), ("Match", w => w.OpportunityId), ("Campaign", w => w.CampaignId),
            ("Contact", w => w.ContactId), ("Title", w => w.Title), ("Subject", w => w.Subject), ("Text", w => w.Body), ("Channel", w => w.Channel),
            ("Destination", w => w.Destination), ("Picture description", w => w.AltText), ("Status", w => w.Status), ("Problem", w => w.Problem),
            ("What was done", w => w.Evidence), ("Owner", w => Name(w.OwnerId)), ("Due", w => w.DueAt), ("Done", w => w.DoneAt),
            ("Minutes", w => w.Minutes), ("Estimated cost", w => w.Cost), ("Currency", w => w.Currency), ("Created", w => w.CreatedAt),
            ("Changed", w => w.UpdatedAt));
        var pictures = db.ActionMedia.AsNoTracking().Where(m => m.WorkspaceId == workspace && actions.Any(w => w.Id == m.WorkItemId &&
            (w.OpportunityId == null || !internalMatches.Contains(w.OpportunityId.Value))));
        await foreach (var picture in pictures.AsAsyncEnumerable().WithCancellation(ct))
        {
            await using var entry = zip.CreateEntry($"pictures/{picture.WorkItemId}.jpg", CompressionLevel.NoCompression).Open();
            await entry.WriteAsync(picture.Jpeg, ct);
        }
        await AddAsync(zip, "campaigns", db.Campaigns.Where(c => c.WorkspaceId == workspace).OrderBy(c => c.Name).ThenBy(c => c.Id), ct,
            ("ID", c => c.Id), ("Product", c => c.ProductId), ("Name", c => c.Name), ("Goal", c => c.Goal), ("Launch", c => c.LaunchOn));
        await AddAsync(zip, "links", db.CampaignLinks.Where(l => l.WorkspaceId == workspace).OrderBy(l => l.CreatedAt).ThenBy(l => l.Id), ct,
            ("ID", l => l.Id), ("Product", l => l.ProductId), ("Campaign", l => l.CampaignId), ("Action", l => l.ActionId),
            ("Page", l => l.LandingPage), ("Reference", l => l.Reference), ("Created", l => l.CreatedAt), ("Stopped", l => l.DisabledAt));
        await AddAsync(zip, "results", db.ManualOutcomes.Where(o => o.WorkspaceId == workspace && o.ReplacedAt == null)
                .OrderBy(o => o.OccurredAt).ThenBy(o => o.IdempotencyKey), ct,
            ("Product", o => o.ProductId), ("Action", o => o.ActionId), ("Time", o => o.OccurredAt), ("Kind", o => o.Kind), ("Count", o => o.Count),
            ("Minutes", o => o.Minutes), ("Spend USD", o => o.SpendCents / 100m), ("Sales USD", o => o.RevenueCents / 100m), ("Note", o => o.Note),
            ("Person", o => Name(o.ActorId)), ("Entered", o => o.CreatedAt));
        await AddAsync(zip, "events", db.ProductEvents.Where(e => e.WorkspaceId == workspace).OrderBy(e => e.OccurredAt).ThenBy(e => e.EventId), ct,
            ("ID", e => e.EventId), ("Product", e => e.ProductId), ("Time", e => e.OccurredAt), ("Kind", e => e.Kind),
            ("First link", e => e.FirstLinkId), ("Last link", e => e.LastLinkId), ("Attribution", e => e.Attribution),
            ("Amount USD", e => e.AmountCents / 100m), ("Refunded USD", e => e.RefundedCents / 100m), ("Refund of", e => e.SaleId));
        await AddAsync(zip, "contacts", db.Contacts.Where(c => c.WorkspaceId == workspace).OrderBy(c => c.Name).ThenBy(c => c.Id), ct,
            ("ID", c => c.Id), ("Product", c => c.ProductId), ("Match", c => c.OpportunityId), ("Name", c => c.Name), ("Email", c => c.Email),
            ("Source", c => c.Source), ("Stage", c => c.Stage), ("May be emailed", c => c.Consent), ("Owner", c => Name(c.OwnerId)),
            ("Follow up", c => c.FollowUpAt), ("Changed", c => c.UpdatedAt));
        await AddAsync(zip, "contact-history", db.JourneyEntries.Where(j => j.WorkspaceId == workspace).OrderBy(j => j.At).ThenBy(j => j.Id), ct,
            ("Contact", j => j.ContactId), ("Time", j => j.At), ("Kind", j => j.Kind), ("Detail", j => j.Detail), ("Person", j => Name(j.ActorId)));
    }

    private static async Task AddAsync<T>(ZipArchive zip, string name, IQueryable<T> rows, CancellationToken ct,
        params (string Name, Func<T, object?> Value)[] columns) where T : class
    {
        await using var file = new StreamWriter(zip.CreateEntry(name + ".csv").Open());
        await file.WriteAsync(Csv.ByteOrderMark + Csv.Line(columns.Select(c => (object?)c.Name)));
        await foreach (var row in rows.AsNoTracking().AsAsyncEnumerable().WithCancellation(ct))
            await file.WriteAsync(Csv.Line(columns.Select(c => c.Value(row))));
    }
}
