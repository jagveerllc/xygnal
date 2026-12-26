using System.Security.Claims;
using Xygnal.Application.Workspaces;

namespace Xygnal.Api.Endpoints;

/// <summary>Teams, members and roles are managed in Accounts. Here people only see which workspaces they can use.</summary>
public static class WorkspaceEndpoints
{
    public static void MapWorkspaceEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/workspaces", (ISender sender, ClaimsPrincipal user, CancellationToken ct) =>
            sender.Send(new ListMyWorkspacesQuery(user.FindFirstValue("sub")!), ct)).RequireAuthorization();
}
