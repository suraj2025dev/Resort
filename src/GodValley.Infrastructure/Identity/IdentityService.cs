using GodValley.Application.Abstractions;
using GodValley.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Infrastructure.Identity;

public class IdentityService(UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles, IRoleAccess access, AppDbContext db) : IIdentityService
{
    public async Task<IdentityResultDto> CreateUserAsync(string userName, string email, string? password, string fullName, string? phone,
        string role, CancellationToken cancellationToken = default)
    {
        var user = new ApplicationUser
        {
            UserName = userName, Email = email, FullName = fullName, PhoneNumber = phone, EmailConfirmed = true,
        };
        var result = password is null ? await users.CreateAsync(user) : await users.CreateAsync(user, password);
        if (!result.Succeeded) return IdentityResultDto.Fail(result.Errors.Select(e => e.Description).ToArray());
        await users.AddToRoleAsync(user, role);
        return IdentityResultDto.Ok(user.Id);
    }

    public async Task<IdentityResultDto> UpdateLoginAsync(string userId, string userName, string? email, string fullName, string? phone)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null) return IdentityResultDto.Fail("User not found.");
        user.UserName = userName;
        user.Email = email ?? user.Email;
        user.FullName = fullName;
        user.PhoneNumber = phone;
        return ToDto(await users.UpdateAsync(user));
    }

    public async Task<string> CreatePasswordCodeAsync(string userId)
    {
        var user = await users.FindByIdAsync(userId) ?? throw new Application.Common.NotFoundException("Login");
        return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(await users.GeneratePasswordResetTokenAsync(user)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public async Task<IReadOnlyDictionary<string, string>> GetStaffRolesAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default)
    {
        var staffRoles = access.StaffRoles;
        var rows = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where userIds.Contains(ur.UserId) select new { ur.UserId, r.Name })
            .ToListAsync(cancellationToken);
        return rows.Where(r => staffRoles.Contains(r.Name!)).GroupBy(r => r.UserId).ToDictionary(g => g.Key, g => g.First().Name!);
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
        // A lock only stops new sign-ins; a new stamp also ends the sessions that are open, at their next check.
        if (lockedOut) await users.UpdateSecurityStampAsync(user);
        return IdentityResultDto.Ok(userId);
    }

    public async Task<string?> GetStaffRoleAsync(string userId)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null) return null;
        var current = await users.GetRolesAsync(user);
        return current.FirstOrDefault(access.StaffRoles.Contains);
    }

    public async Task<IdentityResultDto> SetStaffRoleAsync(string userId, string role)
    {
        var staffRoles = access.StaffRoles;
        if (!staffRoles.Contains(role)) return IdentityResultDto.Fail("Unknown role.");
        var user = await users.FindByIdAsync(userId);
        if (user is null) return IdentityResultDto.Fail("User not found.");
        var remove = (await users.GetRolesAsync(user)).Where(r => r != role && staffRoles.Contains(r)).ToList();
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

    public async Task<IdentityResultDto> CreateRoleAsync(string name) =>
        ToDto(await roles.RoleExistsAsync(name) ? IdentityResult.Success : await roles.CreateAsync(new IdentityRole(name)));

    public async Task<IdentityResultDto> RenameRoleAsync(string name, string newName)
    {
        var role = await roles.FindByNameAsync(name);
        if (role is null) return await CreateRoleAsync(newName);
        var affected = await users.GetUsersInRoleAsync(name);
        role.Name = newName;
        var result = await roles.UpdateAsync(role);
        if (result.Succeeded)
            foreach (var u in affected) await users.UpdateSecurityStampAsync(u);
        return ToDto(result);
    }

    public async Task<IdentityResultDto> DeleteRoleAsync(string name) =>
        ToDto(await roles.FindByNameAsync(name) is { } role ? await roles.DeleteAsync(role) : IdentityResult.Success);

    public async Task<IReadOnlyDictionary<string, int>> CountUsersByRoleAsync() =>
        await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id group ur by r.Name into g select new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key!, x => x.Count);

    public async Task<IReadOnlyList<string>> ListUserIdsInRolesAsync(IReadOnlyCollection<string> roleNames, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        return await (from ur in db.UserRoles
                      join r in db.Roles on ur.RoleId equals r.Id
                      join u in db.Users on ur.UserId equals u.Id
                      where roleNames.Contains(r.Name!) && (u.LockoutEnd == null || u.LockoutEnd < now)
                      select ur.UserId).Distinct().ToListAsync(cancellationToken);
    }

    private static IdentityResultDto ToDto(IdentityResult r) =>
        r.Succeeded ? IdentityResultDto.Ok() : IdentityResultDto.Fail(r.Errors.Select(e => e.Description).ToArray());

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
        u.Country, u.City, u.ZipCode, u.CreatedAtUtc, u.LockoutEnd > DateTimeOffset.UtcNow) { CustomerCode = u.CustomerCode };
}
