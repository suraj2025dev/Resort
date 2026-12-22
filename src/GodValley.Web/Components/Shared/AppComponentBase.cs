using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Common;
using GodValley.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace GodValley.Web.Components.Shared;

/// <summary>Base for pages: gives access to the application services and a consistent way to show errors.</summary>
public abstract class AppComponentBase : ComponentBase
{
    [Inject] protected ServiceRunner Run { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected IClock Clock { get; set; } = default!;
    [Inject] private IRoleAccess Access { get; set; } = default!;
    [CascadingParameter] protected Task<AuthenticationState>? AuthState { get; set; }
    [Inject] private ILogger<AppComponentBase> Logger { get; set; } = default!;

    protected string? ErrorMessage { get; set; }
    protected string? SuccessMessage { get; set; }
    protected bool Busy { get; set; }

    /// <summary>True when the signed-in user's role has the permission. Used to hide buttons; the services check again.</summary>
    protected bool Can(string permission) =>
        AuthState is { IsCompletedSuccessfully: true } && Access.Allows(AuthState.Result.User, permission);

    /// <summary>Runs an action, showing business-rule errors to the user instead of crashing the page.</summary>
    protected async Task<bool> Attempt(Func<Task> action, string? success = null)
    {
        if (Busy) return false;
        Busy = true;
        ErrorMessage = null;
        SuccessMessage = null;
        try
        {
            await action();
            SuccessMessage = success;
            return true;
        }
        catch (DomainException ex) { ErrorMessage = ex.Message; }
        catch (NotFoundException ex) { ErrorMessage = ex.Message; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Unexpected error");
            ErrorMessage = "Something went wrong. Please try again, and contact the administrator if it keeps happening.";
        }
        finally
        {
            Busy = false;
        }
        return false;
    }

    protected void ClearMessages()
    {
        ErrorMessage = null;
        SuccessMessage = null;
    }
}
