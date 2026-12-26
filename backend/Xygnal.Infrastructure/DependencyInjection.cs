using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Channels;
using Jagveer.Platform.Runtime.Email;
using Jagveer.Platform.Runtime.OutsideAccounts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xygnal.Application.Actions;
using Xygnal.Application.Ai;
using Xygnal.Application.Discovery;
using Xygnal.Application.Members;
using Xygnal.Application.Research;
using Xygnal.Infrastructure.Actions;
using Xygnal.Infrastructure.Discovery;
using Xygnal.Infrastructure.Growth;
using Xygnal.Infrastructure.Identity;
using Xygnal.Infrastructure.Research;

namespace Xygnal.Infrastructure;

public static class DependencyInjection
{
    /// <summary>What the AI model does: web research, drafts and matching posts.</summary>
    public static IServiceCollection AddXygnalAi(this IServiceCollection services, IConfiguration config)
    {
        services.AddAi(config);
        services.AddOptions<AiLimits>().Bind(config.GetSection(AiOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AiLimits>, AiLimitsValidator>();
        services.AddTransient<IWebResearch, GoogleResearch>();
        services.AddSingleton<SubscriptionClient>();
        services.AddSingleton<IPageReader>(provider => provider.GetRequiredService<SubscriptionClient>());
        return services;
    }

    /// <summary>The providers' APIs and image processing that the delivery handlers need.</summary>
    public static IServiceCollection AddXygnalDelivery(this IServiceCollection services)
    {
        services.AddOutboundClient(ProviderApi.ClientName, TimeSpan.FromSeconds(15), 1024 * 1024);
        services.AddOutsideAccounts<XygnalDbContext>().AddOAuthProvider<X>().AddOAuthProvider<LinkedIn>().AddOAuthProvider<Instagram>();
        services.AddSingleton<IProviderApi, ProviderApi>();
        services.AddSingleton<IImageProcessor, SkiaImageProcessor>();
        return services;
    }

    /// <summary>What the worker role does in the background: source checks, deliveries, posts to channels, retention, charges, summaries by email and deleted accounts.</summary>
    public static IServiceCollection AddXygnalWorkers(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<DirectoryOptions>().Bind(config.GetSection(DirectoryOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<ConferenceList>();
        services.AddPass<DiscoveryScheduler>("read a source", idle: TimeSpan.FromSeconds(30), atOnce: 4);
        services.AddTransient<IPostJudge, PostJudge>();
        services.AddPass<PostMatching>("match posts", idle: TimeSpan.FromSeconds(15));
        services.AddPass<MatchNews>("tell a channel about matches", idle: TimeSpan.FromMinutes(1));
        services.AddChannelWorker<XygnalDbContext>();
        services.AddPass<Dispatcher>("send a message", idle: TimeSpan.FromSeconds(5));
        services.AddHostedService<GrowthRetention>();
        services.AddScoped<IAccountEraser, AccountEraser>();
        services.AddScoped<ITeamEraser, TeamEraser>();
        services.AddAccountsWorker<XygnalDbContext>();
        services.AddDigests<XygnalDbContext, DigestWriter>();
        return services;
    }

    // Credentials go only to the address that was configured, and nothing about a request is logged.
    private static void AddOutboundClient(this IServiceCollection services, string name, TimeSpan timeout, long maxResponse) =>
        services.AddHttpClient(name, client =>
        {
            client.MaxResponseContentBufferSize = maxResponse;
            client.Timeout = timeout;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
          .RemoveAllLoggers();
}
