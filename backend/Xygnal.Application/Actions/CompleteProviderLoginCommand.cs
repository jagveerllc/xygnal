using Jagveer.Platform.Runtime.OutsideAccounts;
using Jagveer.Platform.Runtime.Outbound;
using Xygnal.Application.Workspaces;

namespace Xygnal.Application.Actions;

/// <summary>The provider sent the browser back to where the sign-in began. Answers the page to open next.</summary>
public sealed record CompleteProviderLoginCommand(SignInReturn<ProviderLogin> Back) : IRequest<string>;

public sealed class CompleteProviderLoginCommandHandler(ChannelService channels, IAuthority authority, AppInstance app)
    : IRequestHandler<CompleteProviderLoginCommand, string>
{
    public async Task<string> Handle(CompleteProviderLoginCommand request, CancellationToken ct)
    {
        var ((workspaceId, userId, target), code, verifier) = request.Back;
        // They may have lost the role meanwhile.
        var actor = await authority.ResolveAsync(workspaceId, userId, ct);
        if (actor is not { IsAdmin: true, IsDelegated: false } || actor.WorkspaceId != workspaceId || actor.UserId != userId)
            throw new RuleException(403, "Administrator access required.");

        var page = $"/w/{Uri.EscapeDataString(actor.Slug)}/settings/connections?productId={target.ProductId}&login=";
        if (code is null) return page + "canceled";
        if (channels.SignIn(target.Channel) is not { } provider) return page + "failed";
        try
        {
            var tokens = await provider.ExchangeAsync(code, ProviderLogin.Callback(app, target.Channel), verifier, ct);
            await channels.ConnectAsync(actor,
                new GrantInput(target.ProductId, target.Channel, tokens.AccessToken, target.ExpiresAt, CanPublish: true), tokens, ct);
            return page + "connected";
        }
        catch (Exception error) when (error is OAuthRefusedException or OutboundException or RuleException)
        {
            return page + "failed";
        }
    }
}
