using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Common;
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

/// <summary>Creates staff roles and decides which features each one can use.</summary>
public class StaffRoleService(IAppDbContext db, IIdentityService identity, IRoleAccess access, ICurrentUser user)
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
        if (permissions.FirstOrDefault(p => !user.Can(p)) is { } extra)
            throw new DomainException($"You can't give access you don't have yourself ({Permissions.All.First(p => p.Key == extra).Label}).");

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
