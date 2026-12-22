using GodValley.Application.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Infrastructure.Identity;

public class IdentityService(UserManager<ApplicationUser> users) : IIdentityService
{
    public async Task<IdentityResultDto> CreateUserAsync(string userName, string email, string password, string fullName, string? phone,
        string role, CancellationToken cancellationToken = default)
    {
        var user = new ApplicationUser
        {
            UserName = userName, Email = email, FullName = fullName, PhoneNumber = phone, EmailConfirmed = true,
        };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded) return IdentityResultDto.Fail(result.Errors.Select(e => e.Description).ToArray());
        await users.AddToRoleAsync(user, role);
        return IdentityResultDto.Ok(user.Id);
    }

    public async Task<IdentityResultDto> ResetPasswordAsync(string userId, string newPassword)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null) return IdentityResultDto.Fail("User not found.");
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var result = await users.ResetPasswordAsync(user, token, newPassword);
        return result.Succeeded ? IdentityResultDto.Ok(userId) : IdentityResultDto.Fail(result.Errors.Select(e => e.Description).ToArray());
    }

    public async Task<IdentityResultDto> ChangePasswordAsync(string userId, string currentPassword, string newPassword)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null) return IdentityResultDto.Fail("User not found.");
        var result = await users.ChangePasswordAsync(user, currentPassword, newPassword);
        return result.Succeeded ? IdentityResultDto.Ok(userId) : IdentityResultDto.Fail(result.Errors.Select(e => e.Description).ToArray());
    }

    public async Task<IdentityResultDto> SetLockedOutAsync(string userId, bool lockedOut)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null) return IdentityResultDto.Fail("User not found.");
        await users.SetLockoutEnabledAsync(user, true);
        await users.SetLockoutEndDateAsync(user, lockedOut ? DateTimeOffset.MaxValue : null);
        return IdentityResultDto.Ok(userId);
    }

    public async Task<string?> GetStaffRoleAsync(string userId)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null) return null;
        var current = await users.GetRolesAsync(user);
        return Roles.StaffRoles.Select(r => r.Role).FirstOrDefault(current.Contains);
    }

    public async Task<IdentityResultDto> SetStaffRoleAsync(string userId, string role)
    {
        if (!Roles.StaffRoles.Any(r => r.Role == role)) return IdentityResultDto.Fail("Unknown role.");
        var user = await users.FindByIdAsync(userId);
        if (user is null) return IdentityResultDto.Fail("User not found.");
        var remove = (await users.GetRolesAsync(user)).Where(r => r != role && Roles.StaffRoles.Any(s => s.Role == r)).ToList();
        if (remove.Count > 0)
        {
            var removed = await users.RemoveFromRolesAsync(user, remove);
            if (!removed.Succeeded) return IdentityResultDto.Fail(removed.Errors.Select(e => e.Description).ToArray());
        }
        if (!await users.IsInRoleAsync(user, role))
        {
            var added = await users.AddToRoleAsync(user, role);
            if (!added.Succeeded) return IdentityResultDto.Fail(added.Errors.Select(e => e.Description).ToArray());
        }
        // Sign-in cookies carry roles: refresh the stamp so the change applies at the next sign-in check.
        await users.UpdateSecurityStampAsync(user);
        return IdentityResultDto.Ok(userId);
    }

    public async Task<UserProfileDto?> GetProfileAsync(string userId)
    {
        var u = await users.FindByIdAsync(userId);
        return u is null ? null : ToDto(u);
    }

    public async Task<IdentityResultDto> UpdateProfileAsync(string userId, string fullName, string? phone, string? address, string? country,
        string? city, string? zipCode)
    {
        var u = await users.FindByIdAsync(userId);
        if (u is null) return IdentityResultDto.Fail("User not found.");
        u.FullName = fullName.Trim();
        u.PhoneNumber = phone;
        u.Address = address;
        u.Country = country;
        u.City = city;
        u.ZipCode = zipCode;
        var r = await users.UpdateAsync(u);
        return r.Succeeded ? IdentityResultDto.Ok(userId) : IdentityResultDto.Fail(r.Errors.Select(e => e.Description).ToArray());
    }

    public async Task<IReadOnlyList<UserProfileDto>> ListUsersInRoleAsync(string role)
    {
        var list = await users.GetUsersInRoleAsync(role);
        return list.OrderByDescending(u => u.CreatedAtUtc).Select(ToDto).ToList();
    }

    private static UserProfileDto ToDto(ApplicationUser u) => new(u.Id, u.UserName ?? "", u.Email ?? "", u.FullName, u.PhoneNumber, u.Address,
        u.Country, u.City, u.ZipCode, u.CreatedAtUtc, u.LockoutEnd > DateTimeOffset.UtcNow);
}
