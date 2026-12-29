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
using Microsoft.Extensions.Logging;

namespace GodValley.Application.Features.Staff;

public sealed record StaffRowDto(Guid Id, string Code, string FullName, string? Photo, string? Department, string? Designation, string? Branch,
    string Email, string Phone, string? AlternatePhone, DateOnly JoinDate, EmploymentStatus Status, string? UserName)
{
    /// <summary>Back-office role of the login; empty for staff who have none.</summary>
    public string? Role { get; init; }
    public string? UserId { get; init; }
}

/// <summary>What the resort keeps about a staff member. The person fills in the rest (<see cref="StaffProfileInput"/>).</summary>
public class StaffInput
{
    public Guid? Id { get; set; }
    [Required(ErrorMessage = "Full name is mandatory"), StringLength(150)] public string FullName { get; set; } = "";
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required(ErrorMessage = "Contact is mandatory"), StringLength(30)] public string Phone { get; set; } = "";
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
    /// <summary>The email is used when this is empty.</summary>
    public string? UserName { get; set; }
    /// <summary>Usually empty: the person then chooses their own through a password link.</summary>
    public string? Password { get; set; }
    public string? ConfirmPassword { get; set; }
    /// <summary>Back-office role of the login (one of the roles under Settings &gt; Roles).</summary>
    public string Role { get; set; } = Roles.Staff;
    /// <summary>Features on top of the role (set when loading; changed under Settings &gt; Roles, not saved here).</summary>
    public IReadOnlyList<string> ExtraPermissions { get; set; } = [];
    /// <summary>Features taken away from what the role gives (set and changed like the extras).</summary>
    public IReadOnlyList<string> RevokedPermissions { get; set; } = [];
}

/// <summary>The part of the staff record that belongs to the person themselves.</summary>
public class StaffProfileInput
{
    public string? Photo { get; set; }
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
    public List<ExperienceLine> Experience { get; set; } = [];
    public List<EducationLine> Education { get; set; } = [];

    public class ExperienceLine
    {
        public DateOnly? From { get; set; }
        public DateOnly? To { get; set; }
        public string? Designation { get; set; }
        public string? Company { get; set; }
        public string? Details { get; set; }
        public bool IsEmpty => From is null && To is null && string.IsNullOrWhiteSpace(Designation + Company + Details);
    }

    public class EducationLine
    {
        public DateOnly? From { get; set; }
        public DateOnly? To { get; set; }
        public string? Course { get; set; }
        public string? College { get; set; }
        public bool IsEmpty => From is null && To is null && string.IsNullOrWhiteSpace(Course + College);
    }
}

/// <summary>Everything the page about one staff member shows.</summary>
public sealed record StaffDetailsDto(StaffMember Staff, string? Role, string? Supervisor);

/// <summary>A link where a staff member chooses their password, and whether it was also emailed to them.</summary>
public sealed record PasswordLinkDto(string Url, string Email, bool Emailed);

public class StaffService(IAppDbContext db, ICodeGenerator codes, IIdentityService identity, IEmailService email, ILogger<StaffService> logger, StaffRoleService roles, IRoleAccess access,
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
                x.Phone, x.AlternatePhone, x.JoinDate, x.EmploymentStatus, x.UserName) { UserId = x.UserId })
            .ToListAsync(ct);
        var given = await identity.GetStaffRolesAsync(rows.Select(r => r.UserId).OfType<string>().ToList(), ct);
        rows = rows.ConvertAll(r => r with { Role = r.UserId is null ? null : given.GetValueOrDefault(r.UserId) });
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

    public async Task<StaffDetailsDto?> GetDetailsAsync(Guid id, CancellationToken ct = default) => await DetailsAsync(await GetAsync(id, ct), ct);

    /// <summary>The signed-in person's own record; empty for a login that isn't linked to a staff member.</summary>
    public async Task<StaffDetailsDto?> GetMineAsync(CancellationToken ct = default) => user.UserId is not { } id ? null
        : await DetailsAsync(await db.StaffMembers.IgnoreQueryFilters().AsNoTracking().Include(s => s.Branch).Include(s => s.Department)
            .Include(s => s.Designation).FirstOrDefaultAsync(s => s.UserId == id, ct), ct);

    public async Task<string?> GetMyPhotoAsync(CancellationToken ct = default) => user.UserId is not { } id ? null
        : await db.StaffMembers.IgnoreQueryFilters().Where(s => s.UserId == id).Select(s => s.Photo).FirstOrDefaultAsync(ct);

    private async Task<StaffDetailsDto?> DetailsAsync(StaffMember? staff, CancellationToken ct)
    {
        if (staff is null) return null;
        // The supervisor can work at another branch.
        var supervisor = staff.SupervisorId is not { } s ? null
            : await db.StaffMembers.IgnoreQueryFilters().Where(x => x.Id == s).Select(x => x.FullName).FirstOrDefaultAsync(ct);
        return new StaffDetailsDto(staff, staff.UserId is null ? null : await identity.GetStaffRoleAsync(staff.UserId), supervisor);
    }

    /// <summary>Saves what the signed-in person filled in about themselves. It never touches their name, email, contact or official details.</summary>
    public async Task SaveMyProfileAsync(StaffProfileInput input, CancellationToken ct = default)
    {
        var id = user.UserId ?? throw new DomainException("Sign in first.");
        var staff = await db.StaffMembers.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.UserId == id, ct)
            ?? throw new DomainException("Your login isn't linked to a staff record. Ask an administrator to create one.");
        if (input.DateOfBirth > DateOnly.FromDateTime(DateTime.UtcNow)) throw new DomainException("Date of birth can't be in the future.");
        staff.UpdateProfile(input.AlternatePhone, input.Gender, input.MaritalStatus, input.BloodGroup, input.DateOfBirth, input.CitizenshipNumber,
            input.PassportNumber, input.DrivingLicenceNumber, input.CurrentAddress, input.PermanentAddress, input.Bio,
            input.Experience.Where(e => !e.IsEmpty).Select(e => new StaffExperience(
                e.From ?? throw new DomainException("Choose when each job in your experience started."), e.To, e.Designation ?? "", e.Company ?? "", e.Details)),
            input.Education.Where(e => !e.IsEmpty).Select(e => new StaffEducation(
                e.From ?? throw new DomainException("Choose when each course in your education started."), e.To, e.Course ?? "", e.College ?? "")));
        staff.SetPhoto(input.Photo);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Makes a link where the person chooses their own password, and emails it when a mail server is set up. The link is also returned,
    /// so it can be handed over another way.
    /// </summary>
    public async Task<PasswordLinkDto> SendPasswordLinkAsync(Guid staffId, string siteUrl, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.StaffManage);
        var staff = await db.StaffMembers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == staffId, ct) ?? throw new NotFoundException("Staff member");
        if (staff.UserId is null) throw new DomainException("This staff member has no login.");
        if (staff.EmploymentStatus == EmploymentStatus.Resigned) throw new DomainException("Resigned staff can't sign in.");
        EnsureCanManage(await identity.GetStaffRoleAsync(staff.UserId), staff);
        // The page asks for the email of the login, which can differ from the staff record for older logins.
        var address = (await identity.GetProfileAsync(staff.UserId))?.Email is { Length: > 0 } login ? login : staff.Email;
        var url = $"{siteUrl.TrimEnd('/')}/Account/ResetPassword?email={Uri.EscapeDataString(address)}&code={await identity.CreatePasswordCodeAsync(staff.UserId)}";
        if (!email.IsConfigured) return new PasswordLinkDto(url, address, false);
        try
        {
            var name = System.Net.WebUtility.HtmlEncode(staff.FullName);
            await email.SendAsync(address, "Your God Valley Resort staff login", $"""
                <p>Hello {name},</p>
                <p>You have a staff login at God Valley Resort. <a href="{System.Net.WebUtility.HtmlEncode(url)}">Choose your password</a> to start.
                The link works for one day.</p>
                <p>Sign in with this email address, then complete your profile and add your picture.</p>
                """, ct);
            return new PasswordLinkDto(url, address, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The login exists either way; the link can still be handed over.
            logger.LogWarning(ex, "The password link for staff {Code} could not be emailed", staff.Code);
            return new PasswordLinkDto(url, address, false);
        }
    }

    public async Task<StaffInput> GetInputAsync(Guid id, CancellationToken ct = default)
    {
        var s = await db.StaffMembers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Staff member");
        var role = s.UserId is null ? null : await identity.GetStaffRoleAsync(s.UserId);
        return new StaffInput
        {
            Id = s.Id, FullName = s.FullName, Email = s.Email, Phone = s.Phone, BranchId = s.BranchId, DepartmentId = s.DepartmentId,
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
        var newEmail = input.Email.Trim();
        if (await db.StaffMembers.IgnoreQueryFilters().AnyAsync(s => s.Id != input.Id && s.Email.ToLower() == newEmail.ToLower(), ct))
            throw new DomainException("A staff member with this email already exists.");
        if (input.Id is null)
        {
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

        // People sign in and get their password link with the email, so changing it needs the same access as managing the login.
        var contactChanged = (staff.FullName, staff.Email, staff.Phone) != (input.FullName.Trim(), newEmail, input.Phone.Trim());
        if (staff.UserId is not null && staff.Email != newEmail) EnsureCanManage(await identity.GetStaffRoleAsync(staff.UserId), staff);
        var oldEmail = staff.Email;
        staff.UpdateContact(input.FullName, input.Email, input.Phone);
        staff.UpdateOfficial(input.BranchId, input.DepartmentId, input.DesignationId, input.SupervisorId, input.JoinDate, input.EmploymentStatus,
            input.MonthlySalary);

        if (input.CreateLogin && staff.UserId is null)
        {
            EnsureCanAssign(input.Role);
            var userName = string.IsNullOrWhiteSpace(input.UserName) ? staff.Email : input.UserName.Trim();
            var password = string.IsNullOrWhiteSpace(input.Password) ? null : input.Password;
            if (password is not null && password != input.ConfirmPassword) throw new DomainException("Password and confirm password must match.");
            var result = await identity.CreateUserAsync(userName, staff.Email, password, staff.FullName, staff.Phone, input.Role, ct);
            if (!result.Succeeded) throw new DomainException(string.Join(" ", result.Errors));
            staff.LinkUser(result.UserId!, userName);
            notifications.AddForUser(staff.UserId, NotificationKind.Account, "Welcome to the team",
                "Please complete your profile and add your picture.", "admin/profile/edit");
        }
        else if (staff.UserId is not null && input.Id is not null)
        {
            if (contactChanged)
            {
                // A username that was the email follows it.
                var userName = staff.UserName == oldEmail ? staff.Email : staff.UserName!;
                var updated = await identity.UpdateLoginAsync(staff.UserId, userName, staff.Email == oldEmail ? null : staff.Email, staff.FullName, staff.Phone);
                if (!updated.Succeeded) throw new DomainException(string.Join(" ", updated.Errors));
                staff.LinkUser(staff.UserId, userName);
            }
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
