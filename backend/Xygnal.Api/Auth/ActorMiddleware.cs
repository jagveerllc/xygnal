using System.Security.Claims;
using Xygnal.Application.Workspaces;

namespace Xygnal.Api.Auth;

/// <summary>
/// Fills in the request's <see cref="Actor"/> on the routes of a workspace, and wherever a key or an assistant is used.
/// After <c>UseAccounts()</c>, which stores what Accounts says about the person, and before the endpoints.
/// </summary>
internal sealed class ActorMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var (user, slug) = (context.User, context.GetRouteValue("slug") as string);
        var delegated = user.AgentId() != null;
        if (user.FindFirstValue("sub") is { } sub && (slug != null || delegated))
        {
            var actor = context.RequestServices.GetRequiredService<Actor>();
            await context.RequestServices.GetRequiredService<WorkspaceAccess>().FillAsync(actor, sub, slug,
                user.AgentWorkspaceId(), delegated ? ApiKeyRules.Scopes.Where(s => user.HasScope(s) || user.HasScope(AssistantAdmission.PermissionPrefix + s)) : null,
                context.RequestAborted);
            if (delegated) actor.Plan.RequireFeature("agents", "This workspace's plan doesn't include API keys and connected assistants.");
        }
        await next(context);
    }
}
