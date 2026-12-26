using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace Xygnal.Application.Growth;

/// <summary>Adds contacts from a CSV file, or shows what adding them would do (<c>Preview</c>).</summary>
public sealed record ImportContactsCommand(Actor Actor, ContactImport Input) : IRequest<ContactImportResult>;

public sealed class ImportContactsCommandValidator : AbstractValidator<ImportContactsCommand>
{
    public ImportContactsCommandValidator()
    {
        RuleFor(x => x.Input.Data).Must(data => data != null && Encoding.UTF8.GetByteCount(data) <= CsvFile.MaxBytes)
            .WithMessage("Supply a CSV file of at most 1 MiB.");
        RuleFor(x => x.Input.Mapping).Must(mapping => mapping is not { Count: > 5 }).WithMessage("Too many column mappings.");
    }
}

public sealed class ImportContactsCommandHandler(IXygnalDbContext db, IDataProtectionProvider protection, TimeProvider clock)
    : IRequestHandler<ImportContactsCommand, ContactImportResult>
{
    private static readonly CreateContactCommandValidator Row = new();

    public async Task<ContactImportResult> Handle(ImportContactsCommand request, CancellationToken ct)
    {
        var (actor, input) = request;
        GrowthRules.RequireAdmin(actor);
        var errors = new List<RowError>();
        var rows = new List<(int Row, string Key, ContactRequest Contact)>();
        foreach (var (number, get) in CsvFile.Read(input.Data, input.Mapping))
        {
            if (get == null)
            {
                errors.Add(new(number, "The number of columns differs from the header."));
                continue;
            }
            var permission = Rules.Clean(get("permission"));
            var contact = new ContactRequest(input.ProductId, get("name") ?? "", get("email") ?? "", get("source") ?? "",
                Rules.Clean(get("stage"))?.ToLowerInvariant(), Consent: permission != null, Proof: permission);
            if (Row.Validate(new CreateContactCommand(actor, contact)).Errors is [var error, ..]) errors.Add(new(number, error.ErrorMessage));
            else rows.Add((number, GrowthRules.AddressKey(input.ProductId, contact.Email), contact));
        }
        if (rows.Count + errors.Count == 0) throw new RuleException(400, "The file has no rows.");

        var keys = rows.Select(r => r.Key).ToArray();
        await using var transaction = await CreateContactCommandHandler.BeginAsync(db, actor, input.ProductId, ct);
        var known = (await db.Contacts.Where(c => c.WorkspaceId == actor.WorkspaceId && c.ProductId == input.ProductId &&
            keys.Contains(c.AddressKey)).Select(c => c.AddressKey).ToListAsync(ct)).ToHashSet();
        var optedOut = (await db.EmailSuppressions.Where(s => s.WorkspaceId == actor.WorkspaceId && s.ProductId == input.ProductId &&
            keys.Contains(s.AddressKey)).Select(s => s.AddressKey).ToListAsync(ct)).ToHashSet();
        var fresh = new List<ContactRequest>();
        var duplicates = 0;
        foreach (var (number, key, row) in rows)
        {
            if (!known.Add(key)) duplicates++;
            else if (row.Consent && optedOut.Contains(key))
                errors.Add(new(number, "This person opted out of emails. Import them without a permission."));
            else fresh.Add(row);
        }
        var result = new ContactImportResult(fresh.Count, duplicates, [.. errors.OrderBy(e => e.Row)], fresh);
        if (fresh.Count == 0) return result;
        await CreateContactCommandHandler.RequireRoomAsync(db, actor, fresh.Count, ct);
        if (input.Preview) return result;

        var now = clock.GetUtcNow();
        foreach (var row in fresh)
        {
            var contact = CreateContactCommandHandler.New(protection, actor, row);
            db.Contacts.Add(contact);
            ContactConsent.Record(db, contact, actor.UserId, "imported", contact.Source, now);
            if (row.Consent) await ContactConsent.OptInAsync(db, contact, actor.UserId, row.Proof, now, ct);
        }
        await db.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
        return result;
    }
}
