using Jagveer.Platform.Runtime.OutsideAccounts;
using Jagveer.Platform.Runtime.Outbound;
using Xygnal.Domain.Actions;

namespace Xygnal.Application.Actions;

/// <summary>The account behind a credential, as its provider describes it.</summary>
public sealed record ProviderAccount(string Id, string Author, bool IsTeam, bool CanPost, string? ExternalId = null,
    Guid? WorkspaceId = null);

/// <summary>What a provider answered. Uncertain when it may have accepted the request.</summary>
public sealed record DeliveryReceipt(string Status, string? Id = null, string? Problem = null)
{
    public static readonly DeliveryReceipt Uncertain = new("uncertain",
        Problem: "The provider may have accepted this. Verify it manually. There will be no automatic retry.");
}

public sealed record ReplyView(string? Id, string? Body);

/// <summary>Requests to the channels' providers. They are never retried or redirected.</summary>
public interface IProviderApi
{
    /// <exception cref="OAuthRefusedException">The provider no longer accepts the credential.</exception>
    /// <exception cref="OutboundException">The provider doesn't answer.</exception>
    Task<ProviderAccount> IdentityAsync(ChannelGrant grant, string token, CancellationToken ct);

    /// <summary>Refuses a reply whose parent is gone or has another audience.</summary>
    Task CheckParentAsync(ChannelGrant grant, string token, WorkItem action, Guid? workspaceId, CancellationToken ct);

    Task<IReadOnlyList<ReplyView>> RepliesAsync(ChannelGrant grant, string token, WorkItem action, Guid? workspaceId, CancellationToken ct);

    /// <summary>Uploads an image without publishing it, and returns the provider's ID of it.</summary>
    Task<string> StageImageAsync(ChannelGrant grant, string token, WorkItem action, string imageUrl, CancellationToken ct);

    Task<DeliveryReceipt> PublishAsync(ResolvedAction action, string token, Guid deliveryId, string? container,
        Guid? providerWorkspace, CancellationToken ct);
}
