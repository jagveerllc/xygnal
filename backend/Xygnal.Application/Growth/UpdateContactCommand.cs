using Microsoft.AspNetCore.DataProtection;
using Xygnal.Application.Actions;
using Xygnal.Application.Members;

namespace Xygnal.Application.Growth;

public sealed record UpdateContactCommand(Actor Actor, Guid Id, ContactUpdate Input) : IRequest<ContactView>;

public sealed class UpdateContactCommandValidator : AbstractValidator<UpdateContactCommand>
{
    public UpdateContactCommandValidator()
    {
        RuleFor(x => x.Input.Name).Text(1, 140, "Name", singleLine: true);
        RuleFor(x => x.Input.Email).Must(GrowthRules.IsAddress).WithMessage("Enter a single email address.")
            .When(x => x.Input.Email != null);
        RuleFor(x => x.Input.Stage).Must(stage => stage == null || GrowthRules.Stages.Contains(stage))
            .WithMessage("Choose a valid relationship stage.");
    }
}

public sealed class UpdateContactCommandHandler(IXygnalDbContext db, IDataProtectionProvider protection, Assignments assignments,
    TimeProvider clock)
    : IRequestHandler<UpdateContactCommand, ContactView>
{
    public async Task<ContactView> Handle(UpdateContactCommand request, CancellationToken ct)
    {
        var (actor, id, input) = request;
        GrowthRules.RequireAdmin(actor);
        await using var transaction = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var contact = await db.Contacts.GetAsync(actor, id, ct);
        Rules.Revision(contact.Revision, input.Revision);
        var given = input.OwnerId != contact.OwnerId;
        if (given) await assignments.RequireMemberAsync(actor, input.OwnerId, ct, admin: true);
        var now = clock.GetUtcNow();
        if (Rules.Clean(input.Email) is { } email)
        {
            var key = GrowthRules.AddressKey(contact.ProductId, email);
            if (key != contact.AddressKey)
            {
                await CreateContactCommandHandler.RequireNewAddressAsync(db, contact, key, ct);
                await Outreach.CancelAsync(db, contact, now, ct);
                contact.Consent = false;
                contact.AddressKey = key;
                contact.OptOutToken = UnsubscribeToken.Create(protection, contact);
                ContactConsent.Record(db, contact, actor.UserId, "address changed",
                    "Email permission reset and pending outreach canceled.", now);
            }
            contact.Email = email;
        }
        contact.Name = Rules.Clean(input.Name)!;
        contact.OwnerId = input.OwnerId;
        contact.Stage = input.Stage ?? GrowthRules.Stages[0];
        contact.FollowUpAt = input.FollowUpAt?.ToUniversalTime();
        ContactConsent.Record(db, contact, actor.UserId, "updated", contact.Stage, now);
        await db.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
        if (given) await CreateContactCommandHandler.TellAsync(assignments, actor, contact, ct);
        return ContactView.Of(contact);
    }
}
