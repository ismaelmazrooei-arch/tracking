using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Infrastructure;

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

public sealed class PermissionHandler(SecurityAdministrationService security, SessionService sessions)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var role = context.User.FindFirstValue(ClaimTypes.Role);
        if (role is null || context.User.Identity?.IsAuthenticated != true)
            return;

        var cancellationToken = context.Resource is HubInvocationContext invocation
            ? invocation.Context.ConnectionAborted
            : (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        if (context.Resource is HubInvocationContext && !await sessions.IsCurrentAsync(context.User, cancellationToken))
            return;

        if ((await security.GetPermissionsAsync(role, cancellationToken)).Contains(requirement.Permission))
            context.Succeed(requirement);
    }
}
