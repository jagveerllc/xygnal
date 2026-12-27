using System.Net;
using Jagveer.Platform.Runtime.Feeds;
using Jagveer.Platform.Runtime.Outbound;
using Xygnal.Application.Discovery;
using Xygnal.Domain.Discovery;

namespace Xygnal.Infrastructure.Discovery;

internal record FetchResult(HttpStatusCode Status, string Body, string? ETag = null,
    DateTimeOffset? ModifiedAt = null, TimeSpan? RetryAfter = null);

/// <summary>Reads a feed or a page, only on the site that a person named.</summary>
public sealed class SubscriptionClient(OutboundHttp http) : IPageReader
{
    public async Task<WebPage?> ReadAsync(string url, CancellationToken ct)
    {
        try
        {
            var answer = await FetchAsync(new() { Kind = "page", Url = url }, ct);
            return answer.Status == HttpStatusCode.OK ? SubscriptionParser.ReadPage(answer.Body) : null;
        }
        // A page without any text is one that nothing can be read from: many are empty until their scripts run.
        catch (Exception ex) when (ex is OutboundException or InvalidDataException) { return null; }
    }

    /// <exception cref="OutboundException">There is no answer, it is too long, or the address leads to another site.</exception>
    internal async Task<FetchResult> FetchAsync(Source source, CancellationToken ct)
    {
        var approved = Site(WebAddress.Fetchable(source.Url));
        var headers = new Dictionary<string, string>
        {
            ["User-Agent"] = "Xygnal/1.0",
            ["Accept"] = source.Kind == "feed" ? Feed.MediaTypes : "text/html, text/plain"
        };
        if (source.ETag != null) headers["If-None-Match"] = source.ETag;
        if (source.ModifiedAt is { } modified) headers["If-Modified-Since"] = modified.ToString("R");
        var response = await http.SendAsync(new(source.Url ?? "")
        {
            Headers = headers, MaxBytes = CsvFile.MaxBytes,
            MayVisit = url => WebAddress.Fetchable(url.AbsoluteUri) is { } next && Site(next) == approved
        }, ct);
        return new(response.Status, response.IsSuccess ? response.Text : "", response.Headers.ETag?.ToString(),
            response.ContentHeaders.LastModified, response.RetryAfter);
    }

    /// <summary>Many sites answer only with or only without <c>www.</c> and send visitors on.</summary>
    private static string? Site(Uri? url) => url?.IdnHost is { } host && host.StartsWith("www.") ? host[4..] : url?.IdnHost;
}
