namespace Xygnal.Application.Growth;

public sealed record AddContactNoteCommand(Actor Actor, Guid Id, NoteRequest Input) : IRequest<ContactView>;

public sealed class AddContactNoteCommandValidator : AbstractValidator<AddContactNoteCommand>
{
    public AddContactNoteCommandValidator() => RuleFor(x => x.Input.Detail).Text(1, 1000, "Note");
}

public sealed class AddContactNoteCommandHandler(IXygnalDbContext db, TimeProvider clock)
    : IRequestHandler<AddContactNoteCommand, ContactView>
{
    public async Task<ContactView> Handle(AddContactNoteCommand request, CancellationToken ct)
    {
        var (actor, id, input) = request;
        GrowthRules.RequireAdmin(actor);
        var contact = await db.Contacts.GetAsync(actor, id, ct);
        Rules.Revision(contact.Revision, input.Revision);
        ContactConsent.Record(db, contact, actor.UserId, "note", Rules.Clean(input.Detail)!, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return ContactView.Of(contact);
    }
}
