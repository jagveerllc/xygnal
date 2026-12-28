using Xygnal.Application.Actions;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>
/// Permission to email a contact. A yes is for one contact, so for one product. A no counts for every product of the workspace,
/// also for those that come after it, and is never forgotten: a later yes counts for its own contact only. Every change is
/// recorded in the contact's history, in the caller's unit of work.
/// </summary>
internal static class ContactConsent
{
    private const string OptIn = "marketing-email opt-in";

    /// <summary>The contact while it may be emailed, else null. Asked again before each dispatch.</summary>
    public static async Task<Contact?> GetAsync(IXygnalDbContext db, Guid workspaceId, Guid productId, Guid contactId, CancellationToken ct)
    {
        var contact = await db.Contacts.AsNoTracking().SingleOrDefaultAsync(c =>
            c.WorkspaceId == workspaceId && c.ProductId == productId && c.Id == contactId && c.Consent, ct);
        if (contact == null) return null;
        var optOuts = (await OptOutsAsync(db, workspaceId, [contact.Email], ct))[contact.Email].ToArray();
        if (optOuts.Length == 0) return contact;
        if (optOuts.Any(s => s.Permanent)) return null;
        var yes = await db.JourneyEntries.Where(x => x.WorkspaceId == workspaceId && x.ProductId == productId &&
                x.ContactId == contactId && x.Kind == OptIn)
            .MaxAsync(x => (DateTimeOffset?)x.At, ct);
        return yes > optOuts.Max(s => s.At) ? contact : null;
    }

    /// <summary>
    /// The opt-outs of each of these addresses. They are kept as digests of a product and an address, and the unsubscribe
    /// links that were sent hold the same digests, so each address is looked up for every product with an opt-out.
    /// </summary>
    public static async Task<ILookup<string, EmailSuppression>> OptOutsAsync(IXygnalDbContext db, Guid workspaceId,
        IEnumerable<string> addresses, CancellationToken ct)
    {
        var all = db.EmailSuppressions.Where(s => s.WorkspaceId == workspaceId);
        var products = await all.Select(s => s.ProductId).Distinct().ToListAsync(ct);
        var keys = addresses.Distinct().SelectMany(_ => products, (address, product) =>
            (Address: address, Key: GrowthRules.AddressKey(product, address))).ToArray();
        var wanted = keys.Select(k => k.Key).ToArray();
        var found = await all.Where(s => wanted.Contains(s.AddressKey)).ToDictionaryAsync(s => s.AddressKey, ct);
        return keys.Where(k => found.ContainsKey(k.Key)).ToLookup(k => k.Address, k => found[k.Key]);
    }

    /// <summary>The one-click address for the contact's emails. Null when the app isn't reachable over HTTPS.</summary>
    public static string? UnsubscribeUrl(AppInstance app, Contact contact) =>
        WebAddress.IsHttps(app.PublicUrl) ? app.PublicUrl + "/api/unsubscribe/" + contact.OptOutToken : null;

    public static async Task OptInAsync(IXygnalDbContext db, Contact contact, Guid userId, string? proof, DateTimeOffset now,
        CancellationToken ct)
    {
        var optOuts = (await OptOutsAsync(db, contact.WorkspaceId, [contact.Email], ct))[contact.Email].ToArray();
        // Bulk recreation and imports never revive a suppressed address. A fresh interactive
        // decision on the existing record is required and cannot override provider suppression.
        if (optOuts.Any(s => s.Permanent) || optOuts.Length > 0 && db.Entry(contact).State == EntityState.Added)
            throw new RuleException(409, "This address is suppressed. It cannot be opted in here.");
        contact.Consent = true;
        Record(db, contact, userId, OptIn, Rules.Clean(proof)!, now);
    }

    public static Task SuppressAsync(IXygnalDbContext db, Contact contact, Guid? userId, string reason, bool permanent,
        DateTimeOffset now, CancellationToken ct) =>
        SuppressAsync(db, contact.WorkspaceId, contact.ProductId, contact.Email, userId, reason, permanent, now, ct);

    /// <summary>
    /// The provider reported a bounce or a complaint about an address, which need not be a contact's any more. Only a new
    /// operator decision could reverse this.
    /// </summary>
    public static Task SuppressAddressAsync(IXygnalDbContext db, Guid workspaceId, Guid productId, string address,
        DateTimeOffset now, CancellationToken ct) => SuppressAsync(db, workspaceId, productId, address, null,
            "Provider reported an undeliverable address or complaint.", true, now, ct);

    /// <summary>
    /// Somebody opted out through a link of a contact that is gone, so all there is of them is a digest. They may be a contact
    /// of another product still.
    /// </summary>
    public static async Task SuppressGoneAsync(IXygnalDbContext db, Guid workspaceId, Guid productId, string addressKey,
        string reason, DateTimeOffset now, CancellationToken ct)
    {
        var addresses = await db.Contacts.Where(c => c.WorkspaceId == workspaceId && c.ProductId != productId).Select(c => c.Email)
            .Distinct().ToListAsync(ct);
        if (addresses.Find(a => GrowthRules.AddressKey(productId, a) == addressKey) is { } address)
            await SuppressAsync(db, workspaceId, productId, address, null, reason, false, now, ct);
        else await KeepAsync(db, workspaceId, productId, addressKey, false, now, ct);
    }

    private static async Task SuppressAsync(IXygnalDbContext db, Guid workspaceId, Guid productId, string address, Guid? userId,
        string reason, bool permanent, DateTimeOffset now, CancellationToken ct)
    {
        var changed = await KeepAsync(db, workspaceId, productId, GrowthRules.AddressKey(productId, address), permanent, now, ct);
        // The same person can be a contact of several products.
        var keys = (await db.Products.Where(p => p.WorkspaceId == workspaceId).Select(p => p.Id).ToListAsync(ct))
            .ConvertAll(id => GrowthRules.AddressKey(id, address));
        foreach (var contact in await db.Contacts.Where(c => c.WorkspaceId == workspaceId && keys.Contains(c.AddressKey)).ToListAsync(ct))
        {
            if (!(changed && contact.ProductId == productId) && !contact.Consent && contact.FollowUpAt == null) continue;
            contact.Consent = false;
            contact.FollowUpAt = null;
            await Outreach.CancelAsync(db, contact, now, ct);
            Record(db, contact, userId, "opt-out", reason, now);
        }
    }

    /// <summary>Keeps an opt-out, with when it was last said. False when it was known already.</summary>
    private static async Task<bool> KeepAsync(IXygnalDbContext db, Guid workspaceId, Guid productId, string addressKey, bool permanent,
        DateTimeOffset now, CancellationToken ct)
    {
        var known = await db.EmailSuppressions.SingleOrDefaultAsync(s =>
            s.WorkspaceId == workspaceId && s.ProductId == productId && s.AddressKey == addressKey, ct);
        if (known != null && (known.Permanent || !permanent))
        {
            known.At = now;
            return false;
        }
        if (known == null)
            db.EmailSuppressions.Add(known = new EmailSuppression { WorkspaceId = workspaceId, ProductId = productId, AddressKey = addressKey });
        (known.Permanent, known.At) = (permanent, now);
        return true;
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
