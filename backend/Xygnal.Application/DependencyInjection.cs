using Jagveer.Platform.Runtime.Handlers;
using Microsoft.Extensions.DependencyInjection;
using Xygnal.Application.Actions;
using Xygnal.Application.Ai;
using Xygnal.Application.Discovery;
using Xygnal.Application.Members;
using Xygnal.Application.Workspaces;

namespace Xygnal.Application;

public static class DependencyInjection
{
    /// <summary>
    /// The handlers, their validators and the services they share. The API and the tests both use it, so a test runs the
    /// same pipeline as HTTP and MCP. Needs an <see cref="IXygnalDbContext"/> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddXygnalApplication(this IServiceCollection services)
    {
        services.AddHandlers(typeof(DependencyInjection).Assembly);
        services.AddScoped<WorkspaceAccess>();
        services.AddScoped<IAuthority>(provider => provider.GetRequiredService<WorkspaceAccess>());
        services.AddScoped<OpportunityAccess>();
        services.AddScoped<Ingestion>();
        services.AddScoped<ChannelService>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<AiRequests>();
        services.AddScoped<Assignments>();
        services.AddScoped<TeamNews>();
        return services;
    }
}
