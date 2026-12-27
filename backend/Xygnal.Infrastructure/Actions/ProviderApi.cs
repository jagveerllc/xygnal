using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Jagveer.Platform.Runtime.OutsideAccounts;
using Jagveer.Platform.Runtime.SignIn;
using Xygnal.Application.Actions;
using Xygnal.Domain.Actions;

namespace Xygnal.Infrastructure.Actions;

/// <summary>Only fixed HTTPS origins or the operator's Caxadia instance. No automatic retries or redirects.</summary>
public sealed class ProviderApi(IHttpClientFactory clients, IEnumerable<OAuthProvider> signIns) : IProviderApi
{
    public const string ClientName = "Xygnal.Delivery";
    private static string? Field(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static bool Yes(JsonElement row, string key) => row.ValueKind == JsonValueKind.Object &&
        row.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    private async Task<HttpResponseMessage> Request(ChannelGrant g, string token, string path, CancellationToken ct,
        HttpContent? content = null, Guid? key = null)
    {
        using var request = new HttpRequestMessage(content == null ? HttpMethod.Get : HttpMethod.Post, g.Endpoint + path)
            { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (key != null) request.Headers.Add("Idempotency-Key", key.ToString());
        if (g.Channel == Channel.LinkedIn) request.Headers.Add("X-Restli-Protocol-Version", "2.0.0");
        using var client = clients.CreateClient(ClientName);
        return await client.SendAsync(request, ct);
    }

    private async Task<JsonElement> Read(ChannelGrant grant, string token, string path, CancellationToken ct)
    {
        using var response = await Request(grant, token, path, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new OAuthRefusedException($"{grant.Channel} answered 401.", ended: true);
        if (!response.IsSuccessStatusCode)
            throw new RuleException(409, "Provider access could not be verified. Check account permissions and retry.");
        return await JsonAsync(response, ct) is { ValueKind: not JsonValueKind.Undefined } answer ? answer
            : throw new RuleException(502, "This account could not be verified.");
    }

    /// <summary>The body, or an undefined element when it isn't JSON, such as a proxy's own page.</summary>
    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadFromJsonAsync<JsonElement>(ct); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return default; }
    }

    public async Task<ProviderAccount> IdentityAsync(ChannelGrant g, string token, CancellationToken ct)
    {
        switch (g.Channel)
        {
            case Channel.Caxadia:
                if (!SecretTokens.IsWellFormed(token, "caxk_")) break;
                var list = await Read(g, token, "/api/workspaces", ct);
                if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() != 1) break;
                var workspace = list[0];
                if (!Guid.TryParse(Field(workspace, "id"), out var workspaceId) || workspaceId == Guid.Empty ||
                    Field(workspace, "externalId") is not { Length: > 0 } externalId || Field(workspace, "slug") is not { Length: > 0 } handle ||
                    Field(workspace, "kind") is not ("Team" or "Personal")) break;
                var team = Field(workspace, "kind") == "Team";
                // Legacy canPublish also covers article-only keys. Require explicit short-post authority.
                var writable = Yes(workspace, "canPublishPosts") && Yes(workspace, "canPublish") &&
                    Field(workspace, "role") is "Owner" or "Admin" or "Member";
                if (team)
                    writable &= workspace.TryGetProperty("entitlements", out var entitlement) && Yes(entitlement, "included");
                // The workspace's id in Accounts is also the id of the profile that it posts as.
                return new(externalId, "@" + handle, team, writable, externalId, workspaceId);
            default:
                if (signIns.FirstOrDefault(p => p.Id == g.Channel) is not { } network) break;
                var person = await network.DescribeAsync(new OAuthTokens(token), ct);
                return new(person.Id, person.Name, false, true);
        }
        throw new RuleException(409, "Use a workspace API key or a supported professional or member account.");
    }

    public async Task CheckParentAsync(ChannelGrant g, string token, WorkItem w, Guid? workspaceId, CancellationToken ct)
    {
        var thread = await Read(g, token, "/api/posts/" + w.ReplyToId, ct);
        if (thread.ValueKind != JsonValueKind.Object || !thread.TryGetProperty("post", out var parent) || !Yes(parent, "canReply") ||
            Field(parent, "id") != w.ReplyToId.ToString() || Field(parent, "status") != "published" ||
            Field(parent, "audience") != w.Audience ||
            (w.Audience == "team" && (workspaceId == null || Field(parent, "workspaceId") != workspaceId.ToString())))
            throw new RuleException(409, "Parent post is unavailable or its audience does not match this reply.");
    }

    private static bool MatchesPublication(JsonElement post, WorkItem w, ChannelGrant g, Guid? workspaceId) =>
        workspaceId != null && Field(post, "workspaceId") == workspaceId.ToString() &&
        Field(post, "audience") == w.Audience && Field(post, "status") == "published" &&
        Field(post, "kind") == "post" && Field(post, "replyToId") == w.ReplyToId?.ToString() &&
        post.TryGetProperty("author", out var who) && Field(who, "id") == g.ProviderId;

    public async Task<IReadOnlyList<ReplyView>> RepliesAsync(ChannelGrant g, string token, WorkItem w, Guid? workspaceId, CancellationToken ct)
    {
        if (!Guid.TryParse(w.Receipt, out var id)) throw new RuleException(409, "Missing publication receipt.");
        var thread = await Read(g, token, "/api/posts/" + id, ct);
        if (thread.ValueKind != JsonValueKind.Object || !thread.TryGetProperty("post", out var post) ||
            Field(post, "id") != id.ToString() || !MatchesPublication(post, w, g, workspaceId) ||
            !thread.TryGetProperty("replies", out var replies) || replies.ValueKind != JsonValueKind.Array)
            throw new RuleException(409, "This thread is unavailable.");
        return replies.EnumerateArray().Where(r => Field(r, "audience") == w.Audience && Field(r, "status") == "published" &&
              Field(r, "replyToId") == w.Receipt && (w.Audience == "instance" || Field(r, "workspaceId") == Field(post, "workspaceId")))
            .Take(100).Select(r => new ReplyView(Field(r, "id"), Field(r, "body"))).ToArray();
    }

    // Uploading an image does not publish. The worker revalidates approval and permissions before media_publish.
    public async Task<string> StageImageAsync(ChannelGrant grant, string token, WorkItem w, string imageUrl, CancellationToken ct)
    {
        var data = new Dictionary<string, string>
            { ["image_url"] = imageUrl, ["caption"] = w.Body, ["alt_text"] = w.AltText! };
        using var result = await Request(grant, token, $"/{grant.ProviderId}/media", ct, new FormUrlEncodedContent(data));
        if (!result.IsSuccessStatusCode ||
            Field(await JsonAsync(result, ct), "id") is not { Length: > 0 } container ||
            !container.All(char.IsAsciiDigit)) throw new RuleException(409, "Instagram declined this image.");
        for (var i = 0; i < 6; i++)
        {
            var state = await Read(grant, token, $"/{container}?fields=status_code", ct);
            if (Field(state, "status_code") == "FINISHED") return container;
            if (Field(state, "status_code") != "IN_PROGRESS") break;
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
        throw new RuleException(409, "Instagram did not finish processing the image. Check it and create a fresh draft.");
    }

    /// <summary>The provider's own reason, when it gives one that can be shown.</summary>
    private static async Task<string> DeclinedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var declined = $"The provider declined this request ({(int)response.StatusCode}).";
        var answer = await JsonAsync(response, ct);
        var reason = Rules.Clean(Field(answer, "detail") ?? Field(answer, "title") ?? Field(answer, "message"));
        return reason is { Length: <= 300 } && !reason.Any(char.IsControl) ? $"{declined} {reason}" : declined;
    }

    public async Task<DeliveryReceipt> PublishAsync(ResolvedAction action, string token, Guid deliveryId, string? container,
        Guid? providerWorkspace, CancellationToken ct)
    {
        var g = action.Grant;
        var w = action.Work;
        var body = action.FinalBody;
        using var response = g.Channel switch
        {
            Channel.Caxadia => await Request(g, token, "/api/posts", ct, JsonContent.Create(new
            {
                authorId = g.ProviderId, body, audience = w.Audience, replyToId = w.ReplyToId, status = "published", kind = "post"
            }), deliveryId),
            Channel.Resend => await Request(g, token, "/emails", ct, JsonContent.Create(new
            {
                from = g.Author, to = new[] { action.Recipient }, subject = w.Subject, text = body,
                headers = new Dictionary<string, string> {
                    ["List-Unsubscribe"] = $"<{action.UnsubscribeUrl}>",
                    ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click"
                },
                tags = new[] { new { name = "xygnal_delivery", value = deliveryId.ToString() } }
            }), deliveryId),
            Channel.X => await Request(g, token, "/2/tweets", ct, JsonContent.Create(new { text = body })),
            Channel.LinkedIn => await Request(g, token, "/v2/ugcPosts", ct, JsonContent.Create(new
            {
                author = g.ProviderId, lifecycleState = "PUBLISHED",
                specificContent = new Dictionary<string, object> { ["com.linkedin.ugc.ShareContent"] =
                    new { shareCommentary = new { text = body }, shareMediaCategory = "NONE" } },
                visibility = new Dictionary<string, string> { ["com.linkedin.ugc.MemberNetworkVisibility"] = "PUBLIC" }
            })),
            Channel.Instagram when container != null => await Request(g, token, $"/{g.ProviderId}/media_publish", ct,
                new FormUrlEncodedContent(new Dictionary<string, string> { ["creation_id"] = container })),
            _ => throw new RuleException(409, "Channel not available.")
        };
        // A 4xx answer says that nothing was posted, but for 408: then the provider stopped waiting.
        if ((int)response.StatusCode is >= 400 and < 500 and not 408) return new("failed", Problem: await DeclinedAsync(response, ct));
        if (!response.IsSuccessStatusCode) return DeliveryReceipt.Uncertain;
        string? id;
        if (g.Channel == Channel.LinkedIn && response.Headers.TryGetValues("x-restli-id", out var ids))
            id = ids.FirstOrDefault();
        else
        {
            var data = await JsonAsync(response, ct);
            id = g.Channel == Channel.X && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("data", out var post)
                ? Field(post, "id") : Field(data, "id");
            if (g.Channel == Channel.Caxadia && !MatchesPublication(data, w, g, providerWorkspace)) return DeliveryReceipt.Uncertain;
            if (g.Channel is Channel.Caxadia or Channel.Resend)
            {
                if (!Guid.TryParse(id, out var receipt) || receipt == Guid.Empty) return DeliveryReceipt.Uncertain;
                id = receipt.ToString();
            }
        }
        return id is { Length: > 0 and <= 250 } ? new(g.Channel == Channel.Resend ? "accepted" : "published", id) : DeliveryReceipt.Uncertain;
    }
}
