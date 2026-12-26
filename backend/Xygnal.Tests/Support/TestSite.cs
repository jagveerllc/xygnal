using Jagveer.Platform.Runtime.Outbound;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Infrastructure.Discovery;

namespace Xygnal.Tests;

/// <summary>A site that feeds and pages come from.</summary>
internal static class TestSite
{
    /// <summary>The real client, with answers from the test instead of the internet.</summary>
    public static SubscriptionClient Client(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var services = new ServiceCollection().AddLogging().AddOutbound(new ConfigurationBuilder().Build());
        services.AddHttpClient(OutboundHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new Site(answer));
        return new(services.BuildServiceProvider().GetRequiredService<OutboundHttp>());
    }

    private sealed class Site(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }
}
