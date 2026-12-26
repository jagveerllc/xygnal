using System.Globalization;
using Jagveer.Platform.Contracts.Accounts;
using Jagveer.Platform.Runtime.Email;
using Xygnal.Application.Actions;
using Xygnal.Application.Discovery;
using Xygnal.Application.Workspaces;
using Xygnal.Domain.Actions;

namespace Xygnal.Application.Members;

/// <summary>
/// A person's summary of all their workspaces: what was found since the last one, what is due before the next one, and for
/// admins the sources that stopped working. Like the message about a new owner, it never says who a contact is.
/// </summary>
public sealed class DigestWriter(IXygnalDbContext db, IAuthority authority, OpportunityAccess matches, AppInstance app,
    TimeProvider clock) : IDigestWriter
{
    /// <summary>How many of each sort a workspace shows. A line says how many more there are.</summary>
    private const int Shown = 5;

    /// <summary>More than this isn't counted.</summary>
    private const int Counted = 100;

    private sealed record Part(int Found, int Due, int Stopped, IReadOnlyList<EmailItem> Items);

    private sealed record Dated(string Title, DateOnly Day, Guid ProductId, string Page);

    public async Task<Digest?> WriteAsync(string sub, DigestWindow window, CancellationToken ct)
    {
        var places = await (from account in db.Accounts
                            join member in db.Memberships on account.Id equals member.UserId
                            join workspace in db.Workspaces on member.WorkspaceId equals workspace.Id
                            where account.Sub == sub && workspace.DeletedAt == null
                            orderby workspace.Name, workspace.Id
                            select new { member.WorkspaceId, member.UserId, workspace.Name }).ToListAsync(ct);
        var next = window.To.AddDays(window.Period == DigestPeriod.Daily ? 1 : 7);
        var (parts, home) = (new List<Part>(), app.PublicUrl);
        foreach (var place in places)
        {
            if (await authority.ResolveAsync(place.WorkspaceId, place.UserId, ct) is not { } actor) continue;
            if (places.Count == 1) home = $"{Home(actor)}/today";
            parts.Add(await ReadAsync(actor, places.Count > 1 ? place.Name : null, window, next, ct));
        }

        var counts = new[]
        {
            Count(parts.Sum(p => p.Found), "new match", "new matches"), Count(parts.Sum(p => p.Due), "thing due", "things due"),
            Count(parts.Sum(p => p.Stopped), "source stopped", "sources stopped")
        }.OfType<string>().ToArray();
        if (counts.Length == 0) return null;
        return new Digest($"{(window.Period == DigestPeriod.Daily ? "Today" : "This week")} in Xygnal: {string.Join(", ", counts)}")
        {
            Intro = $"What was found since {Day(window.From)}, and what is due before {Day(next)}.",
            Items = [.. parts.SelectMany(p => p.Items)],
            Action = new("Open Xygnal", home)
        };
    }

    private async Task<Part> ReadAsync(Actor actor, string? workspace, DigestWindow window, DateTimeOffset next, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var home = Home(actor);
        var (others, admins) = (Assignments.Others(db, actor), Assignments.Others(db, actor, admins: true));
        var products = await db.Products.Where(p => p.WorkspaceId == actor.WorkspaceId && !p.IsSample)
            .ToDictionaryAsync(p => p.Id, p => workspace == null ? p.Name : $"{p.Name}, {workspace}", ct);
        var real = products.Keys.ToArray();

        var (today, last) = (DateOnly.FromDateTime(window.To.UtcDateTime), DateOnly.FromDateTime(next.UtcDateTime));
        var closing = await matches.Filter(actor, null, "due", null)
            .Where(o => real.Contains(o.ProductId) && o.Deadline >= today && o.Deadline < last && !others.Any(id => id == o.OwnerId))
            .OrderBy(o => o.Deadline).ThenByDescending(o => o.Score).Take(Counted)
            .Select(o => new { o.Id, o.Title, o.Deadline, o.ProductId, o.AllowExport }).ToListAsync(ct);
        var quiet = ActionAccess.InternalMatches(db, actor.WorkspaceId);
        var actions = await ActionAccess.ToDo(db, actor, now)
            .Where(w => real.Contains(w.ProductId) && w.DueAt >= window.From && w.DueAt < next).OrderBy(w => w.DueAt).Take(Counted)
            .Select(w => new { w.Id, w.Title, w.DueAt, w.ProductId, w.ContactId, w.Channel, IsInternal = quiet.Any(id => id == w.OpportunityId) })
            .ToListAsync(ct);
        Dated[] due =
        [
            .. closing.Select(o => new Dated(o.AllowExport ? o.Title : $"Match {TeamNews.Internal}", o.Deadline!.Value, o.ProductId, $"explore?id={o.Id}"))
                .Concat(actions.Select(w => new Dated(ActionAccess.TitleOutside(w.Title, w.ContactId, w.Channel, w.IsInternal),
                    DateOnly.FromDateTime(w.DueAt!.Value.UtcDateTime), w.ProductId, $"actions?actionId={w.Id}")))
                .OrderBy(d => d.Day)
        ];

        var listed = closing.Select(o => o.Id).ToArray();
        var fresh = matches.Filter(actor, null, "new", null).Where(o => real.Contains(o.ProductId) && !listed.Contains(o.Id)
            && o.FoundAt >= window.From && o.FoundAt < window.To && !others.Any(id => id == o.OwnerId));
        var found = await fresh.CountAsync(ct);
        var best = await fresh.OrderByDescending(o => o.Score).ThenByDescending(o => o.FoundAt).Take(Shown)
            .Select(o => new { o.Id, o.Title, o.Reason, o.ProductId, o.AllowExport }).ToListAsync(ct);

        var people = !actor.IsAdmin ? 0 : await db.Contacts.CountAsync(c => c.WorkspaceId == actor.WorkspaceId && real.Contains(c.ProductId)
            && c.FollowUpAt >= window.From && c.FollowUpAt < next && !admins.Any(id => id == c.OwnerId), ct);
        var stopped = !actor.IsAdmin ? [] : (await db.Sources.AsNoTracking().Where(s => s.WorkspaceId == actor.WorkspaceId
            && real.Contains(s.ProductId) && s.Status == "failed").ToListAsync(ct)).Where(StoppedNow).ToArray();

        List<EmailItem> items =
        [
            .. due.Take(Shown).Select(d => new EmailItem(d.Title,
                $"{(d.Day < today ? "Was due" : "Due")} {Day(d.Day)} · {products[d.ProductId]}", $"{home}/{d.Page}")),
            .. More(due.Length, "more due", "today"),
            .. people == 0 ? [] : new[] { new EmailItem($"Follow up with {Count(people, "person", "people")}", workspace, $"{home}/contacts") },
            .. best.Select(o => new EmailItem(o.AllowExport ? o.Title : $"Match {TeamNews.Internal}",
                $"New match · {products[o.ProductId]}" + (o.AllowExport ? $"\n{o.Reason}" : ""), $"{home}/explore?id={o.Id}")),
            .. More(found, "more new matches", "explore?status=new"),
            .. stopped.Select(s => new EmailItem($"{s.Name} stopped working",
                $"Nothing came in since {Day(s.LastSuccessAt ?? s.AuthorizedAt)} · {products[s.ProductId]}", $"{home}/sources"))
        ];
        return new(found, due.Length + people, stopped.Length, items);

        IEnumerable<EmailItem> More(int all, string what, string page) =>
            all > Shown ? [new($"{all - Shown} {what}", workspace, $"{home}/{page}")] : [];

        // Said once, a day after a refresh that should have worked.
        bool StoppedNow(Domain.Discovery.Source source) =>
            (source.LastSuccessAt ?? source.AuthorizedAt).AddHours(source.IntervalHours + 24) is var late && late >= window.From && late < window.To;
    }

    private string Home(Actor actor) => $"{app.PublicUrl}/w/{Uri.EscapeDataString(actor.Slug)}";

    private static string? Count(int count, string one, string many) => count switch { 0 => null, 1 => "1 " + one, _ => $"{count} {many}" };

    private static string Day(DateTimeOffset at) => Day(DateOnly.FromDateTime(at.UtcDateTime));

    private static string Day(DateOnly day) => day.ToString("d MMMM", CultureInfo.InvariantCulture);
}
