using Jagveer.Platform.Runtime.SignIn;
using Xygnal.Domain.Identity;

namespace Xygnal.Application.Calendar;

/// <param name="Url">Only right after it was made: the database keeps a hash.</param>
public sealed record CalendarLinkView(DateTimeOffset CreatedAt, string? Url = null);

/// <summary>Whether the person has a calendar address for this workspace.</summary>
public sealed record GetCalendarLinkQuery(Actor Actor) : IRequest<CalendarLinkView?>;

/// <summary>Makes a new address. The one before stops working.</summary>
public sealed record CreateCalendarLinkCommand(Actor Actor) : IRequest<CalendarLinkView>;

public sealed record DeleteCalendarLinkCommand(Actor Actor) : IRequest;

public sealed class CalendarLinkHandler(IXygnalDbContext db, AppInstance app, TimeProvider clock)
    : IRequestHandler<GetCalendarLinkQuery, CalendarLinkView?>, IRequestHandler<CreateCalendarLinkCommand, CalendarLinkView>,
        IRequestHandler<DeleteCalendarLinkCommand>
{
    internal const string Prefix = "xygnal_calendar_";

    public async Task<CalendarLinkView?> Handle(GetCalendarLinkQuery request, CancellationToken ct) =>
        await FindAsync(request.Actor, ct) is { } link ? new(link.CreatedAt) : null;

    public async Task<CalendarLinkView> Handle(CreateCalendarLinkCommand request, CancellationToken ct)
    {
        var link = await FindAsync(request.Actor, ct);
        var secret = SecretTokens.Create(Prefix);
        if (link == null)
            db.CalendarLinks.Add(link = new() { WorkspaceId = request.Actor.WorkspaceId, UserId = request.Actor.UserId, Hash = "" });
        link.Hash = SecretTokens.Hash(secret);
        link.CreatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return new(link.CreatedAt, $"{app.PublicUrl}/api/calendar/{secret}.ics");
    }

    public async Task Handle(DeleteCalendarLinkCommand request, CancellationToken ct)
    {
        if (await FindAsync(request.Actor, ct) is not { } link) return;
        db.CalendarLinks.Remove(link);
        await db.SaveChangesAsync(ct);
    }

    private Task<CalendarLink?> FindAsync(Actor actor, CancellationToken ct)
    {
        Rules.Require(!actor.IsDelegated);
        return db.CalendarLinks.SingleOrDefaultAsync(l => l.WorkspaceId == actor.WorkspaceId && l.UserId == actor.UserId, ct);
    }
}
