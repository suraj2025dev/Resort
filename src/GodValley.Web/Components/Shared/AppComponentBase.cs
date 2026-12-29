using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
using GodValley.Application.Features.Staff;
using GodValley.Domain.Common;
using GodValley.Domain.Staff;
using GodValley.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace GodValley.Web.Components.Shared;

/// <summary>Base for pages: gives access to the application services and a consistent way to show errors.</summary>
public abstract class AppComponentBase : ComponentBase
{
    [Inject] protected ServiceRunner Run { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] private PageNotice Notice { get; set; } = default!;
    [Inject] protected IClock Clock { get; set; } = default!;
    [Inject] private IRoleAccess Access { get; set; } = default!;
    [CascadingParameter] protected Task<AuthenticationState>? AuthState { get; set; }
    [Inject] private ILogger<AppComponentBase> Logger { get; set; } = default!;

    protected string? ErrorMessage { get; set; }
    protected string? SuccessMessage { get; set; }
    protected bool Busy { get; set; }

    /// <summary>True when the signed-in user has the permission, from their role or personally. Used to hide buttons; the services check again.</summary>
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

    /// <summary>Runs an action that finishes the work on this page, then opens the list with the message on top. When it fails the page stays open and shows why.</summary>
    protected async Task<bool> AttemptThenOpen(string list, Func<Task> action, string success)
    {
        if (!await Attempt(action)) return false;
        GoTo(list, success);
        return true;
    }

    /// <summary>Opens another admin page with a success message on top of it. The layout shows it, so that page needs nothing for it.</summary>
    protected void GoTo(string url, string success)
    {
        Notice.ForNextPage(success);
        Nav.NavigateTo(url);
    }

    /// <summary>Active branches for a staff form, starting with the signed-in person's own branch when they have one.</summary>
    protected async Task<(IReadOnlyList<Branch> Branches, Guid? Selected)> LoadBranchesAsync()
    {
        var branches = (await Run.Do((BranchService s) => s.ListMineAsync())).Where(b => b.IsActive).ToList();
        if (branches.Count <= 1) return (branches, branches.FirstOrDefault()?.Id);
        var userId = AuthState is null ? null : (await AuthState).User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var own = userId is null ? null : (await Run.Do((StaffService s) => s.GetByUserIdAsync(userId)))?.BranchId;
        return (branches, branches.Any(b => b.Id == own) ? own : branches[0].Id);
    }

    protected void ClearMessages()
    {
        ErrorMessage = null;
        SuccessMessage = null;
    }
}
