using System.Security.Cryptography;
using Jagveer.Platform.Runtime.OutsideAccounts;
using Jagveer.Platform.Runtime.Outbound;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Xygnal.Domain.Actions;

namespace Xygnal.Application.Actions;

/// <summary>
/// Connected accounts and whether they may still be used. Each <see cref="ChannelGrant"/> says what an account may do for one
/// product, and has an <see cref="OutsideAccount"/> with its credential.
/// </summary>
public sealed class ChannelService(IXygnalDbContext db, AppInstance app, IOptions<DeliveryOptions> delivery,
    IDataProtectionProvider protection, IProviderApi provider, IOutsideAccounts accounts, IEnumerable<OAuthProvider> signIns,
    TimeProvider clock)
{
    private IDataProtector WebhookSecrets(ChannelGrant grant) => protection.CreateProtector("xygnal.channels.v1",
        grant.WorkspaceId.ToString(), grant.ProductId.ToString(), grant.Channel, grant.Id.ToString(), "webhook");

    public string? Endpoint(string channel) => delivery.Value.Endpoint(channel, app);

    /// <summary>Where people sign in to connect an account of this channel, or null when they can't here.</summary>
    public OAuthProvider? SignIn(string channel) =>
        Endpoint(channel) is null ? null : signIns.FirstOrDefault(p => p.Id == channel && p.Configured);

    public string? WebhookUrl(ChannelGrant grant) =>
        grant.Channel == Channel.Resend ? $"{app.PublicUrl}/api/delivery/resend/{grant.Id}" : null;

    public bool IsActive(ChannelGrant grant) =>
        Endpoint(grant.Channel) == grant.Endpoint && grant.RevokedAt == null && grant.ExpiresAt > clock.GetUtcNow() &&
        (grant.Channel != Channel.Resend || delivery.Value.Resend.IsSender(grant.WorkspaceId, grant.ProductId, grant.Author));

    public void RequireActive(ChannelGrant grant)
    {
        if (!IsActive(grant)) throw new RuleException(409, "This channel is paused, expired or changed.");
    }

    /// <summary>A token or key that works now.</summary>
    public Task<string> TokenAsync(ChannelGrant grant, CancellationToken ct) => UseAsync(grant, Task.FromResult, ct);

    /// <summary>Asks the provider something with the account. When it refuses the token, once more with a new one.</summary>
    private async Task<T> UseAsync<T>(ChannelGrant grant, Func<string, Task<T>> ask, CancellationToken ct)
    {
        RequireActive(grant);
        var id = await db.OutsideAccounts.Where(a => a.OwnerId == grant.Id).Select(a => (Guid?)a.Id).SingleOrDefaultAsync(ct)
            ?? throw new ConnectAgainException(grant.Author);
        try
        {
            // This ends: a token that is refused right after it was renewed is a ConnectAgainException.
            for (var token = await accounts.TokenAsync(id, ct); ; token = await accounts.RenewAsync(token, ct))
            {
                try { return await ask(token.Value); }
                catch (OAuthRefusedException ex) when (ex.Ended) { }
            }
        }
        catch (Exception ex) when (ex is OAuthRefusedException or OutboundException)
        {
            throw new RuleException(502, $"{grant.Author} couldn't be checked with its provider. Try again later.");
        }
    }

    public string? WebhookSecret(ChannelGrant grant)
    {
        if (grant.ProtectedWebhook == null) return null;
        try { return WebhookSecrets(grant).Unprotect(grant.ProtectedWebhook); }
        catch (CryptographicException) { return null; }
    }

    /// <summary>Checks a new account with its provider and stores it. The caller checked who asks and the channel's rules.</summary>
    /// <param name="tokens">What a sign-in gave. Null when the person pasted a key.</param>
    public async Task<ConnectedAccount> ConnectAsync(Actor actor, GrantInput input, OAuthTokens? tokens, CancellationToken ct)
    {
        ActionAccess.RequireAdmin(actor);
        if (Endpoint(input.Channel) is not { } endpoint)
            throw new RuleException(409, "This provider is unavailable. Use a manual handoff.");
        if (!await db.Products.AnyAsync(p => p.WorkspaceId == actor.WorkspaceId && p.Id == input.ProductId && !p.IsSample, ct))
            throw new RuleException(404, "Choose a real product.");
        var grant = new ChannelGrant
        {
            WorkspaceId = actor.WorkspaceId, ProductId = input.ProductId, Channel = input.Channel, CreatedBy = actor.UserId,
            ExpiresAt = input.ExpiresAt.ToUniversalTime(), Endpoint = endpoint, CanPublish = input.CanPublish
        };
        if (input.Channel == Channel.Resend)
        {
            if (input.WebhookId is { } callback)
            {
                if (callback.Version != 4 || await db.ChannelGrants.AnyAsync(g => g.Id == callback, ct))
                    throw new RuleException(409, "Configure a new callback for this account.");
                grant.Id = callback;
            }
            // A restricted sending key cannot look up domain ownership. The operator pins each product's sender.
            if (!delivery.Value.Resend.IsSender(grant.WorkspaceId, grant.ProductId, input.Author!))
                throw new RuleException(400, "Use a verified sender configured for this workspace.");
            grant.Author = grant.ProviderId = input.Author!;
            grant.ProtectedWebhook = WebhookSecrets(grant).Protect(input.WebhookSecret!);
        }
        else
        {
            var account = await IdentifyAsync(grant, input.Token, ct);
            if (grant.Channel == Channel.Caxadia && actor.ExternalId != account.ExternalId)
                throw new RuleException(403, "Choose a Caxadia key from the same workspace.");
            grant.Author = account.Author;
            grant.ProviderId = account.Id;
            grant.IsTeam = account.IsTeam;
            grant.CanRead = grant.Channel == Channel.Caxadia;
            grant.CanPublish &= account.CanPost;
        }
        if (!grant.CanRead && !grant.CanPublish) throw new RuleException(400, "Select publishing permission to connect this account.");

        // Connected again, an account keeps its drafts. An approval doesn't outlive the change of its expiry.
        var known = grant.Channel == Channel.Resend ? null : await db.ChannelGrants.FirstOrDefaultAsync(g => g.ProductId == grant.ProductId &&
            g.Channel == grant.Channel && g.ProviderId == grant.ProviderId && g.RevokedAt == null, ct);
        if (known is null) db.ChannelGrants.Add(grant);
        else
        {
            grant.Id = known.Id;
            db.Entry(known).CurrentValues.SetValues(grant);
        }
        await db.SaveChangesAsync(ct);
        await accounts.ConnectAsync(new NewOutsideAccount(grant.Id, grant.Channel, new OutsideProfile(grant.ProviderId, grant.Author), actor.UserId)
        {
            Tokens = tokens, Key = tokens is null ? input.Token : null
        }, ct);
        return new(grant.Id, grant.Author, grant.CanRead, grant.CanPublish);
    }

    private async Task<ProviderAccount> IdentifyAsync(ChannelGrant grant, string token, CancellationToken ct)
    {
        try { return await provider.IdentityAsync(grant, token, ct); }
        catch (Exception ex) when (ex is OAuthRefusedException or OutboundException)
        {
            throw new RuleException(409, "Provider access could not be verified. Check account permissions and retry.");
        }
    }

    /// <summary>Asks the provider whether the account and its permissions are still the connected ones.</summary>
    public async Task<ProviderAccount> VerifyAccountAsync(ChannelGrant grant, string? externalId, bool publish, CancellationToken ct)
    {
        var account = await UseAsync(grant, token => provider.IdentityAsync(grant, token, ct), ct);
        if (publish && !account.CanPost || account.Id != grant.ProviderId || account.IsTeam != grant.IsTeam ||
            account.Author != grant.Author ||
            grant.Channel == Channel.Caxadia && externalId != null && account.ExternalId != externalId)
            throw new RuleException(409, "Account or permission changed. Reconnect before continuing.");
        return account;
    }

    /// <summary>Checks an action's account and reply target. Returns the Caxadia workspace that the account posts in.</summary>
    public async Task<Guid?> VerifyAsync(ResolvedAction action, CancellationToken ct)
    {
        var grant = action.Grant;
        if (grant.Channel == Channel.Resend)
        {
            // A sending-only key can't be asked about. It has to be there.
            await TokenAsync(grant, ct);
            return null;
        }
        var account = await VerifyAccountAsync(grant, action.ExternalId, true, ct);
        if (action.Work.ReplyToId != null)
            await provider.CheckParentAsync(grant, await TokenAsync(grant, ct), action.Work, account.WorkspaceId, ct);
        return account.WorkspaceId;
    }
}
