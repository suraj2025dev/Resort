using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
using GodValley.Application.Features.Notifications;
using GodValley.Domain.Common;
using GodValley.Domain.Notifications;
using GodValley.Domain.Staff;
using GodValley.Domain.Tasks;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Staff;

public sealed record StaffRowDto(Guid Id, string Code, string FullName, string? Photo, string? Department, string? Designation, string? Branch,
    string Email, string Phone, string? AlternatePhone, DateOnly JoinDate, EmploymentStatus Status, string? UserName);

public class StaffInput
{
    public Guid? Id { get; set; }
    [Required(ErrorMessage = "Full name is mandatory"), StringLength(150)] public string FullName { get; set; } = "";
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required(ErrorMessage = "Contact is mandatory"), StringLength(30)] public string Phone { get; set; } = "";
    public string? AlternatePhone { get; set; }
    public Gender Gender { get; set; }
    public MaritalStatus MaritalStatus { get; set; }
    public string? BloodGroup { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? CitizenshipNumber { get; set; }
    public string? PassportNumber { get; set; }
    public string? DrivingLicenceNumber { get; set; }
    public string? CurrentAddress { get; set; }
    public string? PermanentAddress { get; set; }
    public string? Bio { get; set; }
    public string? Photo { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? DepartmentId { get; set; }
    public Guid? DesignationId { get; set; }
    public Guid? SupervisorId { get; set; }
    public DateOnly JoinDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public EmploymentStatus EmploymentStatus { get; set; }
    public decimal? MonthlySalary { get; set; }

    /// <summary>When set, a back-office login is created for the staff member.</summary>
    public bool CreateLogin { get; set; }
    /// <summary>True when the staff member already has a login (set when loading; not used when saving).</summary>
    public bool HasLogin { get; set; }
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? ConfirmPassword { get; set; }
    /// <summary>Back-office role of the login (one of the roles under Settings &gt; Roles).</summary>
    public string Role { get; set; } = Roles.Staff;
    /// <summary>Features on top of the role (set when loading; changed under Settings &gt; Roles, not saved here).</summary>
    public IReadOnlyList<string> ExtraPermissions { get; set; } = [];
    /// <summary>Features taken away from what the role gives (set and changed like the extras).</summary>
    public IReadOnlyList<string> RevokedPermissions { get; set; } = [];
}

public class StaffService(IAppDbContext db, ICodeGenerator codes, IIdentityService identity, StaffRoleService roles, IRoleAccess access,
    NotificationService notifications, BranchService branches, IStaffBranches staffBranches, ICurrentUser user)
{
    public async Task<PagedResult<StaffRowDto>> ListAsync(string? search, EmploymentStatus? status, Guid? departmentId, int page, int pageSize,
        Guid? branchId = null, CancellationToken ct = default)
    {
        var q = db.StaffMembers.AsNoTracking();
        if (status is not null) q = q.Where(s => s.EmploymentStatus == status);
        if (branchId is not null) q = q.Where(s => s.BranchId == branchId);
        if (departmentId is not null) q = q.Where(s => s.DepartmentId == departmentId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(x => x.FullName.ToLower().Contains(s) || x.Code.ToLower().Contains(s) || x.Email.ToLower().Contains(s) || x.Phone.Contains(s));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(x => x.FullName).Page(page, pageSize)
            .Select(x => new StaffRowDto(x.Id, x.Code, x.FullName, x.Photo, x.Department!.Title, x.Designation!.Title, x.Branch!.Title, x.Email,
                x.Phone, x.AlternatePhone, x.JoinDate, x.EmploymentStatus, x.UserName))
            .ToListAsync(ct);
        return new PagedResult<StaffRowDto>(rows, total, page, pageSize);
    }

    public Task<List<StaffMember>> ListActiveAsync(CancellationToken ct = default) =>
        db.StaffMembers.AsNoTracking().Include(s => s.Branch).Where(s => s.EmploymentStatus != EmploymentStatus.Resigned).OrderBy(s => s.FullName).ToListAsync(ct);

    public Task<StaffMember?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.StaffMembers.AsNoTracking().Include(s => s.Branch).Include(s => s.Department).Include(s => s.Designation)
            .FirstOrDefaultAsync(s => s.Id == id, ct);

    public Task<StaffMember?> GetByUserIdAsync(string userId, CancellationToken ct = default) =>
        db.StaffMembers.AsNoTracking().Include(s => s.Branch).Include(s => s.Department).Include(s => s.Designation)
            .FirstOrDefaultAsync(s => s.UserId == userId, ct);

    public async Task<StaffInput> GetInputAsync(Guid id, CancellationToken ct = default)
    {
        var s = await db.StaffMembers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Staff member");
        var role = s.UserId is null ? null : await identity.GetStaffRoleAsync(s.UserId);
        return new StaffInput
        {
            Id = s.Id, FullName = s.FullName, Email = s.Email, Phone = s.Phone, AlternatePhone = s.AlternatePhone, Gender = s.Gender,
            MaritalStatus = s.MaritalStatus, BloodGroup = s.BloodGroup, DateOfBirth = s.DateOfBirth, CitizenshipNumber = s.CitizenshipNumber,
            PassportNumber = s.PassportNumber, DrivingLicenceNumber = s.DrivingLicenceNumber, CurrentAddress = s.CurrentAddress,
            PermanentAddress = s.PermanentAddress, Bio = s.Bio, Photo = s.Photo, BranchId = s.BranchId, DepartmentId = s.DepartmentId,
            DesignationId = s.DesignationId, SupervisorId = s.SupervisorId, JoinDate = s.JoinDate, EmploymentStatus = s.EmploymentStatus,
            MonthlySalary = s.MonthlySalary, UserName = s.UserName, HasLogin = s.UserId is not null, Role = role ?? Roles.Staff,
            ExtraPermissions = s.ExtraPermissions, RevokedPermissions = s.RevokedPermissions,
        };
    }

    private const string Denied = "You don't have access to manage staff.";

    public async Task<(Guid Id, string Name)> SaveAsync(StaffInput input, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.StaffManage);
        // The administrator works across all branches; everyone else belongs to one.
        if (!(user.IsInRole(Roles.Admin) && input.Role == Roles.Admin && (input.HasLogin || input.CreateLogin)) || input.BranchId is not null)
            input.BranchId = await branches.RequireAsync(input.BranchId, "this staff member", ct);
        StaffMember staff;
        if (input.Id is null)
        {
            if (await db.StaffMembers.IgnoreQueryFilters().AnyAsync(s => s.Email == input.Email.Trim(), ct)) throw new DomainException("A staff member with this email already exists.");
            staff = new StaffMember(await codes.NextAsync("S", 5, ct), input.FullName, input.Email, input.Phone, input.JoinDate);
            db.StaffMembers.Add(staff);
        }
        else staff = await db.StaffMembers.FirstOrDefaultAsync(s => s.Id == input.Id, ct) ?? throw new NotFoundException("Staff member");
        var before = (staff.BranchId, staff.DepartmentId, staff.DesignationId, staff.SupervisorId, staff.EmploymentStatus);

        // Resigning locks the login and coming back opens it, so it needs the same access as managing the login itself.
        var resigned = input.EmploymentStatus == EmploymentStatus.Resigned;
        if (staff.UserId is not null && resigned != (staff.EmploymentStatus == EmploymentStatus.Resigned))
        {
            if (staff.UserId == user.UserId) throw new DomainException("You can't mark yourself as resigned.");
            EnsureCanManage(await identity.GetStaffRoleAsync(staff.UserId), staff);
        }

        staff.UpdatePersonal(input.FullName, input.Email, input.Phone, input.AlternatePhone, input.Gender, input.MaritalStatus, input.BloodGroup,
            input.DateOfBirth, input.CitizenshipNumber, input.PassportNumber, input.DrivingLicenceNumber, input.CurrentAddress,
            input.PermanentAddress, input.Bio);
        staff.UpdateOfficial(input.BranchId, input.DepartmentId, input.DesignationId, input.SupervisorId, input.JoinDate, input.EmploymentStatus,
            input.MonthlySalary);
        staff.SetPhoto(input.Photo);

        if (input.CreateLogin && staff.UserId is null)
        {
            EnsureCanAssign(input.Role);
            if (string.IsNullOrWhiteSpace(input.UserName)) throw new DomainException("Username is required to create a login.");
            if (string.IsNullOrWhiteSpace(input.Password) || input.Password != input.ConfirmPassword)
                throw new DomainException("Password and confirm password must match.");
            var result = await identity.CreateUserAsync(input.UserName.Trim(), input.Email.Trim(), input.Password, input.FullName, input.Phone,
                input.Role, ct);
            if (!result.Succeeded) throw new DomainException(string.Join(" ", result.Errors));
            staff.LinkUser(result.UserId!, input.UserName.Trim());
        }
        else if (staff.UserId is not null && input.Id is not null)
        {
            // Existing login: keep its role in step with the form.
            var current = await identity.GetStaffRoleAsync(staff.UserId);
            if (current != input.Role)
            {
                if (staff.UserId == user.UserId) throw new DomainException("You can't change your own role.");
                EnsureCanManage(current, staff);
                EnsureCanAssign(input.Role);
                var changed = await identity.SetStaffRoleAsync(staff.UserId, input.Role);
                if (!changed.Succeeded) throw new DomainException(string.Join(" ", changed.Errors));
                // Admin includes everything; without this, old extras and revocations would come back if the person is no longer Admin one day.
                if (input.Role == Roles.Admin) staff.SetPersonalAccess([], []);
                notifications.AddForUser(staff.UserId, NotificationKind.Account, $"Your role is now {input.Role}",
                    $"Changed by {user.ToActor().Name}. You may be asked to sign in again.", "admin/profile");
            }
            if (before != (staff.BranchId, staff.DepartmentId, staff.DesignationId, staff.SupervisorId, staff.EmploymentStatus))
                notifications.AddForUser(staff.UserId, NotificationKind.Account, "Your staff details were updated",
                    $"{user.ToActor().Name} changed your branch, department, designation, supervisor or employment status.", "admin/profile");
        }

        // Unfinished work moves along with the person, except for bookings of the branch they leave: those need someone there.
        if (before.BranchId != staff.BranchId)
            foreach (var task in await db.WorkTasks.Where(t => t.AssignedToStaffId == staff.Id && t.Status != WorkTaskStatus.Completed).ToListAsync(ct))
            {
                if (task.BookingId is null) task.SetBranch(staff.BranchId);
                else task.Release();
            }

        await db.SaveChangesAsync(ct);
        if (staff.UserId is not null && (resigned || before.EmploymentStatus == EmploymentStatus.Resigned))
        {
            var locked = await identity.SetLockedOutAsync(staff.UserId, resigned);
            if (!locked.Succeeded) throw new DomainException(string.Join(" ", locked.Errors));
        }
        await staffBranches.ReloadAsync(ct);
        await access.ReloadAsync(ct);
        return (staff.Id, staff.FullName);
    }

    private void EnsureCanAssign(string role)
    {
        if (!roles.CanAssign(role)) throw new DomainException($"You can't manage logins with the role {role}, because it has more access than yours.");
    }

    private void EnsureCanManage(string? role, StaffMember staff)
    {
        if (!roles.CanManage(role, staff.ExtraPermissions)) throw new DomainException($"You can't manage the login of {staff.FullName}, because it has more access than yours.");
    }

    public async Task ResetPasswordAsync(Guid staffId, string newPassword, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.StaffManage);
        var staff = await db.StaffMembers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == staffId, ct) ?? throw new NotFoundException("Staff member");
        if (staff.UserId is null) throw new DomainException("This staff member has no login.");
        EnsureCanManage(await identity.GetStaffRoleAsync(staff.UserId), staff);
        var result = await identity.ResetPasswordAsync(staff.UserId, newPassword);
        if (!result.Succeeded) throw new DomainException(string.Join(" ", result.Errors));
    }

    // Organisation structure -------------------------------------------------

    public Task<List<Department>> ListDepartmentsAsync(CancellationToken ct = default) => db.Departments.AsNoTracking().OrderBy(d => d.Title).ToListAsync(ct);
    public Task<List<Designation>> ListDesignationsAsync(CancellationToken ct = default) => db.Designations.AsNoTracking().OrderBy(d => d.Title).ToListAsync(ct);

    public async Task SaveDepartmentAsync(Guid? id, string title, string code, CancellationToken ct = default)
    {
        if (await db.Departments.AnyAsync(d => d.Code == code.Trim().ToUpper() && d.Id != id, ct)) throw new DomainException($"Code {code} is already used.");
        if (id is null) db.Departments.Add(new Department(title, code));
        else (await db.Departments.FirstAsync(d => d.Id == id, ct)).Update(title, code);
        await db.SaveChangesAsync(ct);
    }

    public async Task SaveDesignationAsync(Guid? id, string title, string code, CancellationToken ct = default)
    {
        if (await db.Designations.AnyAsync(d => d.Code == code.Trim().ToUpper() && d.Id != id, ct)) throw new DomainException($"Code {code} is already used.");
        if (id is null) db.Designations.Add(new Designation(title, code));
        else (await db.Designations.FirstAsync(d => d.Id == id, ct)).Update(title, code);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteDepartmentAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.StaffMembers.IgnoreQueryFilters().AnyAsync(s => s.DepartmentId == id, ct)) throw new DomainException("Staff are assigned to this department.");
        var d = await db.Departments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is not null) { db.Departments.Remove(d); await db.SaveChangesAsync(ct); }
    }

    public async Task DeleteDesignationAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.StaffMembers.IgnoreQueryFilters().AnyAsync(s => s.DesignationId == id, ct)) throw new DomainException("Staff have this designation.");
        var d = await db.Designations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is not null) { db.Designations.Remove(d); await db.SaveChangesAsync(ct); }
    }
}
