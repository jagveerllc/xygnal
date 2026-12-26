// Container entry points must also work before configuration and secrets are mounted.
internal static class ContainerProbe
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var wait = args[0] == "--wait-for-api";
        var endpoint = args switch
        {
            ["--healthcheck"] => "http://127.0.0.1:8080/health/live",
            ["--healthcheck", "ready"] => "http://127.0.0.1:8080/health/ready",
            ["--wait-for-api", var url] => url,
            _ => null
        };
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttp || uri.UserInfo.Length != 0 ||
            uri.PathAndQuery is not ("/health/ready" or "/health/live"))
            return 2;

        using var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false
        }) { Timeout = TimeSpan.FromSeconds(3) };

        do
        {
            try
            {
                using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                if (response.IsSuccessStatusCode) return 0;
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
            {
                // During startup the service can still be missing from DNS or not listening.
            }

            if (wait) await Task.Delay(TimeSpan.FromSeconds(3));
        } while (wait);
        return 1;
    }
}
