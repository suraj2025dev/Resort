using System.Security.Claims;
using GodValley.Application.Abstractions;
using Microsoft.AspNetCore.Components.Authorization;

namespace GodValley.Web.Services;

/// <summary>
/// Runs each application call in its own DI scope, so every operation gets a fresh DbContext.
/// Blazor Server keeps one scope per browser tab for its whole life; sharing a DbContext across a long-lived
/// circuit would leak stale or half-changed entities between operations.
/// </summary>
public sealed class ServiceRunner(IServiceScopeFactory scopes, AuthenticationStateProvider auth)
{
    public async Task<T> Do<TService, T>(Func<TService, Task<T>> work) where TService : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        await PrepareAsync(scope.ServiceProvider);
        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public async Task Do<TService>(Func<TService, Task> work) where TService : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        await PrepareAsync(scope.ServiceProvider);
        await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private async Task PrepareAsync(IServiceProvider services)
    {
        var state = await auth.GetAuthenticationStateAsync();
        ((CurrentUser)services.GetRequiredService<ICurrentUser>()).Principal = state.User;
    }
}

/// <summary>The signed-in user for the current operation.</summary>
public sealed class CurrentUser(IHttpContextAccessor http, IRoleAccess access, IStaffBranches staffBranches) : ICurrentUser
{
    public ClaimsPrincipal? Principal { get; set; }

    private ClaimsPrincipal? User => Principal ?? http.HttpContext?.User;

    public string? UserId => User?.FindFirstValue(ClaimTypes.NameIdentifier);
    public string? UserName => User?.Identity?.Name;
    public string? DisplayName => User?.FindFirstValue("full_name") ?? UserName;
    public bool IsInRole(string role) => User?.IsInRole(role) ?? false;
    public bool Can(string permission) => access.Allows(User, permission);
    public bool IsBranchLimited => staffBranches.InUse && Can(Permissions.Backoffice) && !IsInRole(Roles.Admin);
    public Guid? BranchId => staffBranches.BranchOf(UserId);
}
