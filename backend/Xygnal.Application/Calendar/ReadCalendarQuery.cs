using System.Globalization;
using System.Text;
using Jagveer.Platform.Runtime.SignIn;
using Xygnal.Application.Actions;
using Xygnal.Application.Discovery;
using Xygnal.Application.Members;
using Xygnal.Application.Workspaces;
using Xygnal.Domain.Actions;

namespace Xygnal.Application.Calendar;

/// <summary>
/// The dates that concern a person, as an iCalendar file: the deadlines of the matches they keep and the actions that are
/// due, their own and those that no other member has.
/// </summary>
public sealed record ReadCalendarQuery(string Secret) : IRequest<string>;

public sealed class ReadCalendarQueryHandler(IXygnalDbContext db, IAuthority authority, OpportunityAccess matches, AppInstance app,
    TimeProvider clock) : IRequestHandler<ReadCalendarQuery, string>
{
    /// <summary>How many days a past date stays, and how many dates there are at most of each sort.</summary>
    private const int PastDays = 30, Most = 500;

    public async Task<string> Handle(ReadCalendarQuery request, CancellationToken ct)
    {
        var actor = await FindAsync(request.Secret, ct) ?? throw new RuleException(404, "Calendar not found.");

        var now = clock.GetUtcNow();
        var since = now.AddDays(-PastDays);
        var day = DateOnly.FromDateTime(since.UtcDateTime);
        var others = Assignments.Others(db, actor);
        var deadlines = await matches.Visible(actor).AsNoTracking()
            .Where(o => o.Status == "qualified" && o.Deadline >= day && !others.Any(id => id == o.OwnerId))
            .OrderBy(o => o.Deadline).Take(Most).ToListAsync(ct);
        var quiet = ActionAccess.InternalMatches(db, actor.WorkspaceId);
        var actions = await ActionAccess.ToDo(db, actor, now).Where(w => w.DueAt >= since).OrderBy(w => w.DueAt).Take(Most)
            .Select(w => new { w.Id, w.Title, w.DueAt, w.ContactId, w.Channel, IsInternal = quiet.Any(id => id == w.OpportunityId) }).ToListAsync(ct);

        var home = $"{app.PublicUrl}/w/{Uri.EscapeDataString(actor.Slug)}";
        var file = new CalendarFile("Xygnal", now);
        foreach (var match in deadlines)
            file.Add(match.Id, match.Deadline!.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture), wholeDay: true,
                match.AllowExport ? "Deadline: " + match.Title : $"Deadline: a match {TeamNews.Internal}", $"{home}/explore?id={match.Id}");
        foreach (var action in actions)
            file.Add(action.Id, action.DueAt!.Value.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture), wholeDay: false,
                ActionAccess.TitleOutside(action.Title, action.ContactId, action.Channel, action.IsInternal), $"{home}/actions?actionId={action.Id}");
        return file.ToString();
    }

    /// <summary>Whose calendar it is, or null when the address is wrong or the person has left.</summary>
    private async Task<Actor?> FindAsync(string secret, CancellationToken ct)
    {
        if (!SecretTokens.IsWellFormed(secret, CalendarLinkHandler.Prefix)) return null;
        var hash = SecretTokens.Hash(secret);
        var link = await db.CalendarLinks.AsNoTracking().SingleOrDefaultAsync(l => l.Hash == hash, ct);
        return link == null ? null : await authority.ResolveAsync(link.WorkspaceId, link.UserId, ct);
    }

    /// <summary>Writes RFC 5545: escaped text, and lines of at most 75 bytes.</summary>
    private sealed class CalendarFile
    {
        private readonly StringBuilder _text = new();
        private readonly string _now;

        public CalendarFile(string name, DateTimeOffset now)
        {
            _now = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            Line("BEGIN:VCALENDAR");
            Line("VERSION:2.0");
            Line($"PRODID:-//{name}//EN");
            Line($"X-WR-CALNAME:{name}");
        }

        public void Add(Guid id, string start, bool wholeDay, string title, string url)
        {
            Line("BEGIN:VEVENT");
            Line($"UID:{id}");
            Line($"DTSTAMP:{_now}");
            Line(wholeDay ? $"DTSTART;VALUE=DATE:{start}" : $"DTSTART:{start}");
            Line("SUMMARY:" + Escape(title));
            Line("DESCRIPTION:" + Escape(url));
            Line("URL:" + url);
            Line("TRANSP:TRANSPARENT");
            Line("END:VEVENT");
        }

        public override string ToString() => _text + "END:VCALENDAR\r\n";

        private static string Escape(string text) => text.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,")
            .ReplaceLineEndings("\\n");

        private void Line(string line)
        {
            var bytes = 0;
            foreach (var rune in line.EnumerateRunes())
            {
                if (bytes + rune.Utf8SequenceLength > 75)
                {
                    _text.Append("\r\n ");
                    bytes = 1;
                }
                _text.Append(rune);
                bytes += rune.Utf8SequenceLength;
            }
            _text.Append("\r\n");
        }
    }
}
