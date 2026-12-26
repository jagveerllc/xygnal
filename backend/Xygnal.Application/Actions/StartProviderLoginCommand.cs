using Jagveer.Platform.Runtime.OutsideAccounts;

namespace Xygnal.Application.Actions;

/// <summary>Checks that the person may connect this account by signing in, and answers where.</summary>
public sealed record StartProviderLoginCommand(Actor Actor, StartLogin Target) : IRequest<OAuthProvider>;

public sealed class StartProviderLoginCommandValidator : AbstractValidator<StartProviderLoginCommand>
{
    public StartProviderLoginCommandValidator(TimeProvider clock) => RuleFor(x => x.Target).Must(target => target.CanPublish &&
            target.ExpiresAt > clock.GetUtcNow() && target.ExpiresAt <= clock.GetUtcNow().AddDays(365))
        .WithName("Target").WithMessage("Choose a connection lifetime up to one year and authorize publishing.");
}

public sealed class StartProviderLoginCommandHandler(IXygnalDbContext db, ChannelService channels)
    : IRequestHandler<StartProviderLoginCommand, OAuthProvider>
{
    public async Task<OAuthProvider> Handle(StartProviderLoginCommand request, CancellationToken ct)
    {
        var (actor, target) = request;
        ActionAccess.RequireAdmin(actor);
        if (!Channel.HasSignIn(target.Channel)) throw new RuleException(404, "This channel does not support login.");
        var provider = channels.SignIn(target.Channel) ?? throw new RuleException(409, "This provider is not configured.");
        if (!await db.Products.AnyAsync(p => p.WorkspaceId == actor.WorkspaceId && p.Id == target.ProductId && !p.IsSample, ct))
            throw new RuleException(404, "Choose a real product.");
        return provider;
    }
}
