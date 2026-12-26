using Jagveer.Platform.Runtime;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Channels;
using Jagveer.Platform.Runtime.Database;
using Jagveer.Platform.Runtime.Hosting;
using Jagveer.Platform.Runtime.Keys;
using Jagveer.Platform.Runtime.Outbound;
using Jagveer.Platform.Runtime.Problems;
using Jagveer.Platform.Runtime.Settings;
using Microsoft.Extensions.Options;
using Xygnal.Api;
using Xygnal.Api.Auth;
using Xygnal.Api.Endpoints;
using Xygnal.Api.Mcp;
using Xygnal.Application.Abstractions;
using Xygnal.Application.Actions;
using Xygnal.Application.Ai;
using Xygnal.Application.Growth;
using Xygnal.Application.Research;
using Xygnal.Infrastructure.Identity;

if (args is ["--healthcheck" or "--wait-for-api", ..])
{
    Environment.ExitCode = await ContainerProbe.RunAsync(args);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
config.AddJsonFile("config/appsettings.extra.json", optional: true).AddEnvironmentVariables();

var services = builder.Services;
builder.WebHost.ConfigureKestrel(o =>
{
    o.Limits.MaxRequestBodySize = 12 * 1024 * 1024;
    o.Limits.MaxRequestHeadersTotalSize = 65536;
    o.AddServerHeader = false;
});
services.AddDatabase<XygnalDbContext>(config);
if (await builder.MigrateOnlyAsync()) return;

var role = config["App:Role"]?.ToLowerInvariant() ?? "all";
if (role is not ("api" or "worker" or "all")) throw new InvalidOperationException("App:Role is api, worker or all.");
var instance = InstanceConfigurationReader.ReadProduct(config, "xygnal", "apiKeys", "mcp", "connectors", "research");
var name = instance.Instance.Name ?? "Xygnal";
services.AddSingleton(instance);
services
    .AddHosting<XygnalDbContext>(config)
    .AddProblems()
    .AddAppSecret(config)
    .AddXygnalApplication()
    .AddAccounts<XygnalDbContext>(config, "xygnal")
    .AddPurchases(config, AskResearchCommandHandler.IsPart)
    .AddOutbound(config)
    .AddChannels<XygnalDbContext>()
    .AddRateLimits(config);
services
    .AddSignIn()
    .AddApiKeys<ApiKeyRules>("xygnal_", ApiKeyRules.Scopes)
    .AddConnections<AssistantAdmission>(name, instance.Enabled("mcp") && instance.Enabled("connectors"),
        [.. ApiKeyRules.Scopes.Select(scope => AssistantAdmission.PermissionPrefix + scope)]);
services.AddScoped<ISignInStore, SignInStore>();
services.AddScoped<IXygnalDbContext>(provider => provider.GetRequiredService<XygnalDbContext>());
services.AddScoped<Actor>();
services.AddScoped<WriteGuard>();
services.AddXygnalMcp(instance);
services.AddXygnalAi(config);
services.AddOptions<GrowthOptions>().Bind(config.GetSection(GrowthOptions.SectionName)).ValidateOnStart();
services.AddSingleton<IValidateOptions<GrowthOptions>, GrowthOptionsValidator>();
services.AddOptions<DeliveryOptions>().Bind(config.GetSection(DeliveryOptions.SectionName)).ValidateOnStart();
services.AddSingleton<IValidateOptions<DeliveryOptions>, DeliveryOptionsValidator>();
services.AddXygnalDelivery();
services.AddOpenApi();
if (role is "all" or "worker") services.AddXygnalWorkers(config);

var app = builder.Build();
await app.MigrateAtStartAsync();
app.UseHosting();
app.UseProblems();
app.MapHealth();
if (role is "all" or "api")
{
    app.UseAccounts();
    app.UseMiddleware<ActorMiddleware>();
    app.Use(WriteGuard.BufferRequest);
    app.MapOpenApi();
    app.MapConnections();
    app.MapConfig("Xygnal", instance, provider => new
    {
        ai = provider.GetRequiredService<IOptions<AiLimits>>().Value.Describe(provider.GetRequiredService<AiModels>(),
            provider.GetRequiredService<IOptions<AiOptions>>().Value)
    }, shareTo: "/capture");
    if (instance.Enabled("mcp")) app.MapMcpEndpoints();
    app.MapWorkspaceEndpoints();
    var workspace = app.MapGroup("/api/workspaces/{slug}").RequireAuthorization().AddEndpointFilter(WriteGuard.Filter);
    workspace.MapMemberEndpoints(app);
    app.MapApiKeys();
    app.MapSettings();
    workspace.MapProductEndpoints();
    workspace.MapDiscoveryEndpoints(app);
    workspace.MapActionEndpoints();
    workspace.MapConnectionEndpoints(app);
    workspace.MapCampaignEndpoints();
    workspace.MapContactEndpoints(app);
    workspace.MapEventEndpoints(app);
    workspace.MapResearchEndpoints();
}
await app.RunAsync();

public partial class Program;
