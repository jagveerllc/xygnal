namespace Xygnal.Application.Growth;

public sealed record ChangeConsentCommand(Actor Actor, Guid Id, ConsentRequest Input) : IRequest<ContactView>;

public sealed class ChangeConsentCommandValidator : AbstractValidator<ChangeConsentCommand>
{
    public ChangeConsentCommandValidator()
    {
        When(x => x.Input.Consent, () => RuleFor(x => x.Input.Proof).Text(1, 500, "A record of explicit email permission"))
            .Otherwise(() => RuleFor(x => x.Input.Proof).Text(1, 500, "A reason"));
    }
}

public sealed class ChangeConsentCommandHandler(IXygnalDbContext db, TimeProvider clock)
    : IRequestHandler<ChangeConsentCommand, ContactView>
{
    public async Task<ContactView> Handle(ChangeConsentCommand request, CancellationToken ct)
    {
        var (actor, id, input) = request;
        GrowthRules.RequireAdmin(actor);
        await using var transaction = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var contact = await db.Contacts.GetAsync(actor, id, ct);
        Rules.Revision(contact.Revision, input.Revision);
        var now = clock.GetUtcNow();
        if (input.Consent) await ContactConsent.OptInAsync(db, contact, actor.UserId, input.Proof, now, ct);
        else await ContactConsent.SuppressAsync(db, contact, actor.UserId, Rules.Clean(input.Proof)!, false, now, ct);
        await db.SaveChangesAsync(ct);
        if (transaction != null) await transaction.CommitAsync(ct);
        return ContactView.Of(contact);
    }
}
