using GodValley.Application.Abstractions;
using GodValley.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace GodValley.Web.Components.Account;

/// <summary>Sends identity emails (password reset) through the application's email service.</summary>
internal sealed class IdentityEmailSender(IEmailService email) : IEmailSender<ApplicationUser>
{
    public Task SendConfirmationLinkAsync(ApplicationUser user, string emailAddress, string confirmationLink) =>
        email.SendAsync(emailAddress, "Confirm your email", $"Please confirm your account by <a href='{confirmationLink}'>clicking here</a>.");

    public Task SendPasswordResetLinkAsync(ApplicationUser user, string emailAddress, string resetLink) =>
        email.SendAsync(emailAddress, "Reset your password", $"Please reset your God Valley Resort password by <a href='{resetLink}'>clicking here</a>.");

    public Task SendPasswordResetCodeAsync(ApplicationUser user, string emailAddress, string resetCode) =>
        email.SendAsync(emailAddress, "Reset your password", $"Your password reset code is: {resetCode}");
}
