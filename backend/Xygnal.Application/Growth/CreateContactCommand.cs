using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore.Storage;
using Xygnal.Application.Discovery;
using Xygnal.Application.Members;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

public sealed record CreateContactCommand(Actor Actor, ContactRequest Input) : IRequest<ContactView>;

public sealed class CreateContactCommandValidator : AbstractValidator<CreateContactCommand>
{
    public CreateContactCommandValidator()
    {
        RuleFor(x => x.Input.Name).Text(1, 140, "Name", singleLine: true);
        RuleFor(x => x.Input.Email).Must(GrowthRules.IsAddress).WithMessage("Enter a single email address.");
        RuleFor(x => x.Input.Source).Text(1, 300, "Source");
        RuleFor(x => x.Input.Stage).Must(stage => stage == null || GrowthRules.Stages.Contains(stage))
            .WithMessage("Choose a valid relationship stage.");
        RuleFor(x => x.Input.Proof).Text(1, 500, "A record of explicit email permission").When(x => x.Input.Consent);
    }
}

public sealed class CreateContactCommandHandler(IXygnalDbContext db, IDataProtectionProvider protection, OpportunityAccess matches,
    Assignments assignments, TimeProvider clock)
    : IRequestHandler<CreateContactCommand, ContactView>
{
    public async Task<ContactView> Handle(CreateContactCommand request, CancellationToken ct)
    {
        var (actor, input) = request;
        GrowthRules.RequireAdmin(actor);
        await assignments.RequireMemberAsync(actor, input.OwnerId, ct, admin: true);
        await using var transaction = await BeginAsync(db, actor, input.ProductId, ct);
        await RequireRoomAsync(db, actor, 1, ct);
        if (input.OpportunityId is { } match && (await matches.FindAsync(actor, match, ct)).ProductId != input.ProductId)
            throw new RuleException(400, "Choose a match of this product.");
        var now = clock.GetUtcNow();
        var contact = New(protection, actor, input);
        await RequireNewAddressAsync(db, contact, contact.AddressKey, ct);
        db.Contacts.Add(contact);
        ContactConsent.Record(db, contact, actor.UserId, "created", contact.Source, now);
        if (input.Consent) await ContactConsent.OptInAsync(db, contact, actor.UserId, input.Proof, now, ct);
        await db.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
        await TellAsync(assignments, actor, contact, ct);
        return ContactView.Of(contact);
    }

    internal static async Task<IDbContextTransaction?> BeginAsync(IXygnalDbContext db, Actor actor, Guid productId, CancellationToken ct)
    {
        var transaction = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        if (!await db.Products.AnyAsync(p => p.WorkspaceId == actor.WorkspaceId && p.Id == productId && !p.IsSample, ct))
            throw new RuleException(400, "Choose a real product before adding contacts.");
        return transaction;
    }

    /// <summary>All products share the plan's number of contacts.</summary>
    internal static async Task RequireRoomAsync(IXygnalDbContext db, Actor actor, int count, CancellationToken ct) =>
        actor.RequireRoom("contacts", await db.Contacts.CountAsync(c => c.WorkspaceId == actor.WorkspaceId, ct) + count - 1);

    internal static Contact New(IDataProtectionProvider protection, Actor actor, ContactRequest input)
    {
        var email = Rules.Clean(input.Email)!;
        var contact = new Contact
        {
            WorkspaceId = actor.WorkspaceId, ProductId = input.ProductId, OpportunityId = input.OpportunityId, Revision = 0,
            Name = Rules.Clean(input.Name)!, Email = email, AddressKey = GrowthRules.AddressKey(input.ProductId, email),
            Source = Rules.Clean(input.Source)!, Stage = input.Stage ?? GrowthRules.Stages[0],
            OwnerId = input.OwnerId, FollowUpAt = input.FollowUpAt?.ToUniversalTime()
        };
        contact.OptOutToken = UnsubscribeToken.Create(protection, contact);
        return contact;
    }

    internal static Task TellAsync(Assignments assignments, Actor actor, Contact contact, CancellationToken ct) =>
        assignments.TellAsync(actor, contact.OwnerId, "a contact", $"contacts?contactId={contact.Id}",
            $"contact-{contact.Id}-{contact.Revision}", ct);

    internal static async Task RequireNewAddressAsync(IXygnalDbContext db, Contact contact, string addressKey, CancellationToken ct)
    {
        if (await db.Contacts.AnyAsync(c => c.WorkspaceId == contact.WorkspaceId && c.ProductId == contact.ProductId &&
            c.AddressKey == addressKey, ct))
            throw new RuleException(409, "That address is already in this product. Review the existing contact before editing.");
    }
}
