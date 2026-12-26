using Xygnal.Application.Actions;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>
/// Permission to email a contact. Every change is recorded in the contact's history, in the caller's unit of work.
/// </summary>
internal static class ContactConsent
{
    /// <summary>The contact while it may be emailed, else null. Asked again before each dispatch.</summary>
    public static Task<Contact?> GetAsync(IXygnalDbContext db, Guid workspaceId, Guid productId, Guid contactId, CancellationToken ct) =>
        db.Contacts.AsNoTracking().SingleOrDefaultAsync(c =>
            c.WorkspaceId == workspaceId && c.ProductId == productId && c.Id == contactId && c.Consent &&
            !db.EmailSuppressions.Any(s => s.WorkspaceId == c.WorkspaceId && s.ProductId == c.ProductId &&
                s.AddressKey == c.AddressKey), ct);

    /// <summary>The one-click address for the contact's emails. Null when the app isn't reachable over HTTPS.</summary>
    public static string? UnsubscribeUrl(AppInstance app, Contact contact) =>
        WebAddress.IsHttps(app.PublicUrl) ? app.PublicUrl + "/api/unsubscribe/" + contact.OptOutToken : null;

    public static async Task OptInAsync(IXygnalDbContext db, Contact contact, Guid userId, string? proof, DateTimeOffset now,
        CancellationToken ct)
    {
        var existing = await db.EmailSuppressions.SingleOrDefaultAsync(s => s.WorkspaceId == contact.WorkspaceId &&
            s.ProductId == contact.ProductId && s.AddressKey == contact.AddressKey, ct);
        if (existing != null)
        {
            // Bulk recreation and imports never revive a suppressed address. A fresh interactive
            // decision on the existing record is required and cannot override provider suppression.
            if (existing.Permanent || db.Entry(contact).State == EntityState.Added)
                throw new RuleException(409, "This address is suppressed. It cannot be opted in here.");
            db.EmailSuppressions.Remove(existing);
        }
        contact.Consent = true;
        Record(db, contact, userId, "marketing-email opt-in", Rules.Clean(proof)!, now);
    }

    public static async Task SuppressAsync(IXygnalDbContext db, Contact contact, Guid? userId, string reason, bool permanent,
        DateTimeOffset now, CancellationToken ct)
    {
        var suppression = await db.EmailSuppressions.SingleOrDefaultAsync(s => s.WorkspaceId == contact.WorkspaceId &&
            s.ProductId == contact.ProductId && s.AddressKey == contact.AddressKey, ct);
        if (suppression is null)
            db.EmailSuppressions.Add(new EmailSuppression
            {
                WorkspaceId = contact.WorkspaceId, ProductId = contact.ProductId, AddressKey = contact.AddressKey, Permanent = permanent
            });
        else if (permanent && !suppression.Permanent)
            suppression.Permanent = true;
        else if (!contact.Consent && contact.FollowUpAt == null)
            return;

        contact.Consent = false;
        contact.FollowUpAt = null;
        await Outreach.CancelAsync(db, contact, now, ct);
        Record(db, contact, userId, "opt-out", reason, now);
    }

    /// <summary>The provider reported a bounce or a complaint. Only a new operator decision could reverse this.</summary>
    public static async Task SuppressAddressAsync(IXygnalDbContext db, Guid workspaceId, Guid productId, string address,
        DateTimeOffset now, CancellationToken ct)
    {
        var key = GrowthRules.AddressKey(productId, address);
        var contact = await db.Contacts.SingleOrDefaultAsync(c => c.WorkspaceId == workspaceId && c.ProductId == productId &&
            c.AddressKey == key, ct);
        if (contact != null)
        {
            await SuppressAsync(db, contact, null, "Provider reported an undeliverable address or complaint.", true, now, ct);
            return;
        }
        var suppression = await db.EmailSuppressions.SingleOrDefaultAsync(s => s.WorkspaceId == workspaceId &&
            s.ProductId == productId && s.AddressKey == key, ct);
        if (suppression == null)
            db.EmailSuppressions.Add(suppression = new EmailSuppression { WorkspaceId = workspaceId, ProductId = productId, AddressKey = key });
        suppression.Permanent = true;
    }

    public static void Record(IXygnalDbContext db, Contact contact, Guid? userId, string kind, string detail, DateTimeOffset now)
    {
        contact.Revision++;
        contact.UpdatedAt = now;
        db.JourneyEntries.Add(new JourneyEntry
        {
            WorkspaceId = contact.WorkspaceId, ProductId = contact.ProductId, ContactId = contact.Id, ActorId = userId,
            Kind = kind, Detail = detail, At = now
        });
    }

    /// <summary>Removes a contact, its history and what was drafted for it. An opt-out survives, without the address.</summary>
    public static async Task EraseAsync(IXygnalDbContext db, Contact contact, DateTimeOffset now, CancellationToken ct)
    {
        await Outreach.EraseAsync(db, contact, now, ct);
        db.JourneyEntries.RemoveRange(await db.JourneyEntries.Where(x =>
            x.WorkspaceId == contact.WorkspaceId && x.ContactId == contact.Id).ToListAsync(ct));
        db.Contacts.Remove(contact);
    }
}
