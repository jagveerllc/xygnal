namespace Xygnal.Api.Endpoints;

internal static class RequestBodies
{
    /// <summary>The raw JSON body, which a signature covers. Refuses more than <paramref name="maxBytes"/>.</summary>
    public static async Task<byte[]> ReadSignedJsonAsync(this HttpRequest request, int maxBytes, CancellationToken ct)
    {
        if (!request.HasJsonContentType()) throw new RuleException(415, "Use JSON.");
        var buffer = new byte[maxBytes + 1];
        var length = request.ContentLength > maxBytes ? buffer.Length
            : await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        return length <= maxBytes ? buffer[..length] : throw new RuleException(413, $"Send at most {maxBytes / 1024} KiB.");
    }
}
