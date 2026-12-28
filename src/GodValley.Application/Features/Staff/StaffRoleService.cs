using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Notifications;
using GodValley.Domain.Common;
using GodValley.Domain.Notifications;
using GodValley.Domain.Staff;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Staff;

public sealed record StaffRoleDto(Guid Id, string Name, string? Description, IReadOnlyList<string> Permissions, bool IsBuiltIn, int Users)
{
    public bool IsAdmin => Name == Roles.Admin;
}

public class StaffRoleInput
{
    public Guid? Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public HashSet<string> Permissions { get; set; } = [];
}

/// <summary>A login that can be given features on top of its role.</summary>
public sealed record StaffAccessDto(Guid StaffId, string FullName, string Code, string? Branch, string Role, IReadOnlyList<string> RolePermissions,
    IReadOnlyList<string> Extra)
{
    /// <summary>Extras the role doesn't already include.</summary>
    public IReadOnlyList<string> ExtraBeyondRole => Extra.Except(RolePermissions).ToList();
}

/// <summary>Creates staff roles, decides which features each one can use, and gives single staff members extra features.</summary>
public class StaffRoleService(IAppDbContext db, IIdentityService identity, IRoleAccess access, NotificationService notifications, ICurrentUser user)
{
    private const string Denied = "You don't have access to manage roles.";

    public async Task<IReadOnlyList<StaffRoleDto>> ListAsync(CancellationToken ct = default)
    {
        var roles = await db.StaffRoles.AsNoTracking().ToListAsync(ct);
        var counts = await identity.CountUsersByRoleAsync();
        return roles.OrderBy(r => r.Name != Roles.Admin).ThenByDescending(r => r.IsBuiltIn).ThenBy(r => r.CreatedAtUtc).ThenBy(r => r.Name)
            .Select(r => new StaffRoleDto(r.Id, r.Name, r.Description, r.Permissions, r.IsBuiltIn, counts.GetValueOrDefault(r.Name))).ToList();
    }

    /// <summary>Roles the signed-in user may give to staff: never one with more access than they have themselves.</summary>
    public async Task<IReadOnlyList<StaffRoleDto>> ListAssignableAsync(CancellationToken ct = default) =>
        (await ListAsync(ct)).Where(r => CanAssign(r.Name)).ToList();

    public bool CanAssign(string role) =>
        user.IsInRole(Roles.Admin) || (role != Roles.Admin && access.StaffRoles.Contains(role) && access.PermissionsOf(role).All(user.Can));

    /// <summary>
    /// Whether the signed-in user may manage this login (its role, extra features or password): never one with more access than
    /// they have themselves.
    /// </summary>
    public bool CanManage(string? role, IEnumerable<string> extra) =>
        user.IsInRole(Roles.Admin) || ((role is null || CanAssign(role)) && extra.All(user.Can));

    /// <summary>Staff whose access the signed-in user may extend. Administrators are left out: they already have everything.</summary>
    public async Task<IReadOnlyList<StaffAccessDto>> ListStaffAccessAsync(CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.RolesManage);
        var staff = await db.StaffMembers.AsNoTracking().Include(s => s.Branch)
            .Where(s => s.UserId != null && s.UserId != user.UserId && s.EmploymentStatus != EmploymentStatus.Resigned)
            .OrderBy(s => s.FullName).ToListAsync(ct);
        var result = new List<StaffAccessDto>();
        foreach (var s in staff)
            if (await identity.GetStaffRoleAsync(s.UserId!) is { } role && role != Roles.Admin && CanManage(role, s.ExtraPermissions))
                result.Add(new StaffAccessDto(s.Id, s.FullName, s.Code, s.Branch?.Title, role, access.PermissionsOf(role).ToList(), s.ExtraPermissions));
        return result;
    }

    /// <summary>Replaces what a staff member may do on top of their role. Their role, and everyone else with it, stays as it is.</summary>
    public async Task SaveExtraAccessAsync(Guid staffId, IEnumerable<string> permissions, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.RolesManage);
        var staff = await db.StaffMembers.FirstOrDefaultAsync(s => s.Id == staffId, ct) ?? throw new NotFoundException("Staff member");
        if (staff.UserId is null) throw new DomainException($"{staff.FullName} has no login. Create one on their staff page first.");
        if (staff.UserId == user.UserId) throw new DomainException("You can't change your own access.");
        var role = await identity.GetStaffRoleAsync(staff.UserId) ?? throw new DomainException($"{staff.FullName} has no staff role. Give them one first.");
        if (role == Roles.Admin) throw new DomainException("Admin already has full access.");
        if (!CanManage(role, staff.ExtraPermissions)) throw new DomainException($"{staff.FullName} has more access than you do, so you can't change it.");
        var extra = Permissions.Normalize(permissions).Except(access.PermissionsOf(role)).ToList();
        EnsureHas(extra);

        var before = staff.ExtraPermissions;
        staff.SetExtraPermissions(extra);
        if (staff.ExtraPermissions == before) return;
        var labels = Permissions.All.Where(p => extra.Contains(p.Key)).Select(p => p.Label).ToList();
        var list = labels.Count > 5 ? $"{string.Join(", ", labels.Take(5))} and {labels.Count - 5} more" : string.Join(", ", labels);
        notifications.AddForUser(staff.UserId, NotificationKind.Account, "Your access was changed",
            $"{user.ToActor().Name} {(labels.Count == 0 ? "removed your extra access" : $"set your extra access to: {list}")}.", "admin/profile");
        await db.SaveChangesAsync(ct);
        await access.ReloadAsync(ct);
    }

    private void EnsureHas(IEnumerable<string> permissions)
    {
        if (permissions.FirstOrDefault(p => !user.Can(p)) is { } missing)
            throw new DomainException($"You can't give access you don't have yourself ({Permissions.All.First(p => p.Key == missing).Label}).");
    }

    public async Task SaveAsync(StaffRoleInput input, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.RolesManage);
        var name = input.Name.Trim();
        if (name.Length == 0) throw new DomainException("Role name is required.");
        if (string.Equals(name, Roles.Customer, StringComparison.OrdinalIgnoreCase))
            throw new DomainException("Customer is reserved for website accounts. Choose another name.");
        if (await db.StaffRoles.AnyAsync(r => r.Name.ToLower() == name.ToLower() && r.Id != input.Id, ct))
            throw new DomainException($"There is already a role called {name}.");
        var permissions = Permissions.Normalize(input.Permissions);
        if (permissions.Count == 0) throw new DomainException("Tick at least one feature for this role.");
        EnsureHas(permissions);

        if (input.Id is null)
        {
            Check(await identity.CreateRoleAsync(name));
            db.StaffRoles.Add(new StaffRole(name, input.Description, permissions));
        }
        else
        {
            var role = await LoadEditableAsync(input.Id.Value, ct);
            var oldName = role.Name;
            role.Update(name, input.Description, permissions);
            if (oldName != name) Check(await identity.RenameRoleAsync(oldName, name));
        }
        await db.SaveChangesAsync(ct);
        await access.ReloadAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.RolesManage);
        var role = await LoadEditableAsync(id, ct);
        if (role.IsBuiltIn) throw new DomainException($"{role.Name} is a built-in role and can't be deleted. You can change what it can access.");
        var users = (await identity.CountUsersByRoleAsync()).GetValueOrDefault(role.Name);
        if (users > 0) throw new DomainException($"{users} login(s) still have the role {role.Name}. Give them another role first.");
        db.StaffRoles.Remove(role);
        await db.SaveChangesAsync(ct);
        Check(await identity.DeleteRoleAsync(role.Name));
        await access.ReloadAsync(ct);
    }

    private async Task<StaffRole> LoadEditableAsync(Guid id, CancellationToken ct)
    {
        var role = await db.StaffRoles.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Role");
        if (role.Name == Roles.Admin) throw new DomainException("Admin always has full access and can't be changed.");
        if (!CanAssign(role.Name)) throw new DomainException($"{role.Name} has more access than you do, so you can't change it.");
        return role;
    }

    private static void Check(IdentityResultDto r)
    {
        if (!r.Succeeded) throw new DomainException(string.Join(" ", r.Errors));
    }
}
