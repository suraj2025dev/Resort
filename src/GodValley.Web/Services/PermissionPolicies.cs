using System.Security.Claims;
using GodValley.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;

namespace GodValley.Web.Services;

/// <summary>Makes every permission usable as an authorization policy: <c>[Authorize(Policy = Permissions.RoomsView)]</c>.</summary>
public static class PermissionPolicies
{
    public static IServiceCollection AddPermissionPolicies(this IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
        services.AddAuthorization(o =>
        {
            foreach (var key in Permissions.All.Select(p => p.Key).Append(Permissions.Backoffice))
                o.AddPolicy(key, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(key)));
        });
        return services;
    }

    public static bool Allows(this IRoleAccess access, ClaimsPrincipal? user, string permission) =>
        user is not null && access.Allows(user.FindFirstValue(ClaimTypes.NameIdentifier), user.FindAll(ClaimTypes.Role).Select(c => c.Value), permission);

    private sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

    private sealed class PermissionHandler(IRoleAccess access) : AuthorizationHandler<PermissionRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
        {
            if (access.Allows(context.User, requirement.Permission)) context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }
}
