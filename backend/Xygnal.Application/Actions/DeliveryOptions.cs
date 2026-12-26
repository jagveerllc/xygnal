using Microsoft.Extensions.Options;

namespace Xygnal.Application.Actions;

/// <summary>Settings from the <c>Delivery</c> configuration section. Every channel is off by default.</summary>
public sealed class DeliveryOptions
{
    public const string SectionName = "Delivery";

    public bool Enabled { get; set; }

    /// <summary>Accepts access tokens of X, LinkedIn and Instagram that the operator distributes, besides sign-in.</summary>
    public bool AllowUserTokens { get; set; }

    public CaxadiaDeliveryOptions Caxadia { get; set; } = new();
    public ResendDeliveryOptions Resend { get; set; } = new();
    public SignInDeliveryOptions Instagram { get; set; } = new();
    public SignInDeliveryOptions X { get; set; } = new();
    public SignInDeliveryOptions LinkedIn { get; set; } = new();

    /// <summary>The settings of a channel that people connect by signing in, or null for the others.</summary>
    public SignInDeliveryOptions? SignIn(string channel) => channel switch
    {
        Channel.Instagram => Instagram,
        Channel.X => X,
        Channel.LinkedIn => LinkedIn,
        _ => null
    };

    /// <summary>The origin that a channel's requests go to, or null while the channel is off.</summary>
    public string? Endpoint(string channel, AppInstance app)
    {
        // Providers call back and fetch images over HTTPS.
        if (!Enabled || !WebAddress.IsHttps(app.PublicUrl) || SignIn(channel) is { HasClient: false } && !AllowUserTokens) return null;
        return channel switch
        {
            Channel.Caxadia when Caxadia.Enabled => Caxadia.Origin?.Trim().TrimEnd('/'),
            Channel.Resend when Resend.Enabled => "https://api.resend.com",
            Channel.Instagram when Instagram is { Enabled: true, AdvancedAccess: true } => "https://graph.instagram.com",
            Channel.X when X is { Enabled: true, CostApproved: true } => "https://api.x.com",
            Channel.LinkedIn when LinkedIn.Enabled => "https://api.linkedin.com",
            // No Reddit API reads or writes pending approved terms, data agreement and workflow review.
            _ => null
        };
    }
}

public sealed class CaxadiaDeliveryOptions
{
    public bool Enabled { get; set; }

    /// <summary>The Caxadia instance to post to: an https origin.</summary>
    public string? Origin { get; set; }
}

public sealed class ResendDeliveryOptions
{
    public bool Enabled { get; set; }

    /// <summary>The one verified sender of each product, by workspace ID and product ID.</summary>
    public Dictionary<string, Dictionary<string, string>> Senders { get; set; } = [];

    public bool IsSender(Guid workspaceId, Guid productId, string address)
    {
        static bool Same(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);
        return Senders.Where(w => Same(w.Key, workspaceId.ToString())).SelectMany(w => w.Value)
            .Any(p => Same(p.Key, productId.ToString()) && Same(p.Value, address));
    }
}

/// <summary>A channel that people connect by signing in with the provider.</summary>
public sealed class SignInDeliveryOptions
{
    public bool Enabled { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>Instagram only: Meta approved the app for accounts other than its own testers'.</summary>
    public bool AdvancedAccess { get; set; }

    /// <summary>X only: the operator accepts X's charges for each post.</summary>
    public bool CostApproved { get; set; }

    public bool HasClient => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

public sealed class DeliveryOptionsValidator : IValidateOptions<DeliveryOptions>
{
    public ValidateOptionsResult Validate(string? name, DeliveryOptions options) =>
        options is { Enabled: true, Caxadia.Enabled: true } &&
            !(WebAddress.IsHttps(options.Caxadia.Origin) && new Uri(options.Caxadia.Origin!).GetLeftPart(UriPartial.Authority) == options.Caxadia.Origin!.Trim().TrimEnd('/'))
            ? ValidateOptionsResult.Fail("Delivery:Caxadia:Origin must be the https origin of a Caxadia instance.")
            : ValidateOptionsResult.Success;
}
