using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace Xygnal.Application.Actions;

/// <summary>Connects an account with a key that the person pastes.</summary>
public sealed record ConnectAccountCommand(Actor Actor, GrantInput Input) : IRequest<ConnectedAccount>;

public sealed class ConnectAccountCommandValidator : AbstractValidator<ConnectAccountCommand>
{
    public ConnectAccountCommandValidator(TimeProvider clock)
    {
        RuleFor(x => x.Input.Channel).Must(channel => Channel.All.Contains(channel) && channel != Channel.Manual)
            .WithMessage("Unknown channel.");
        RuleFor(x => x.Input.Token).Must(IsSecret).WithMessage("Supply a valid credential.");
        RuleFor(x => x.Input.ExpiresAt).Must(at => at > clock.GetUtcNow() && at <= clock.GetUtcNow().AddDays(365))
            .WithMessage("Choose an expiry within one year.");
        When(x => x.Input.Channel == Channel.Resend, () => RuleFor(x => x.Input).Must(input =>
                MailAddress.TryCreate(input.Author, out var from) && from.Address == input.Author &&
                input.Token?.StartsWith("re_", StringComparison.Ordinal) == true &&
                IsSecret(input.WebhookSecret) && ResendSignature.IsSecret(input.WebhookSecret!))
            .WithName("Input").WithMessage("Use a verified sender, a sending-only key and the webhook's signing secret."));
    }

    private static bool IsSecret(string? secret) =>
        secret is { Length: > 8 and <= 8192 } && secret.All(c => c is >= '!' and <= '~');
}

public sealed class ConnectAccountCommandHandler(ChannelService channels, IOptions<DeliveryOptions> delivery)
    : IRequestHandler<ConnectAccountCommand, ConnectedAccount>
{
    public Task<ConnectedAccount> Handle(ConnectAccountCommand request, CancellationToken ct)
    {
        ActionAccess.RequireAdmin(request.Actor);
        Rules.Require(!Channel.HasSignIn(request.Input.Channel) || delivery.Value.AllowUserTokens,
            "Use provider sign-in for this account.");
        return channels.ConnectAsync(request.Actor, request.Input, null, ct);
    }
}
