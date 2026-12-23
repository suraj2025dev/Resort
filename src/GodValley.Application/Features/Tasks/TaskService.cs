using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
using GodValley.Application.Features.Notifications;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Notifications;
using GodValley.Domain.Packages;
using GodValley.Domain.Tasks;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Tasks;

public class TaskInput
{
    public Guid? Id { get; set; }
    [Required, StringLength(200)] public string Title { get; set; } = "";
    public DateTime StartAt { get; set; } = DateTime.Today.AddHours(10);
    public DateTime DueAt { get; set; } = DateTime.Today.AddHours(11);
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    public TaskCategory Category { get; set; } = TaskCategory.Task;
    public Guid? AssignedToStaffId { get; set; }
    /// <summary>Used while nobody is assigned; otherwise the task is for the assignee's branch.</summary>
    public Guid? BranchId { get; set; }
    public int RemindMinutesBefore { get; set; } = WorkTask.DefaultReminder;
    [StringLength(4000)] public string? Details { get; set; }
}

/// <summary>Open tasks for the to-do list. <paramref name="Total"/> can be more than the listed items.</summary>
/// <param name="CanTake">The user may take unassigned tasks: they assign tasks and have a staff record.</param>
/// <param name="Everyone">The list holds everyone's tasks, not only the user's own and unassigned ones.</param>
public sealed record TodoListDto(IReadOnlyList<WorkTask> Items, int Total, int Overdue, Guid? StaffId, bool CanTake, bool Everyone);

public class TaskService(IAppDbContext db, ICodeGenerator codes, ICurrentUser user, IClock clock, NotificationService notifications,
    BranchService branches)
{
    private bool SeesAll => user.Can(Permissions.TasksManage);

    /// <summary>Everyone's tasks for users who assign tasks; otherwise only the user's own.</summary>
    private IQueryable<WorkTask> Visible()
    {
        if (SeesAll) return db.WorkTasks;
        var userId = user.UserId;
        return db.WorkTasks.Where(t => db.StaffMembers.Any(s => s.Id == t.AssignedToStaffId && s.UserId == userId));
    }

    public async Task<PagedResult<WorkTask>> ListAsync(string? search, WorkTaskStatus? status, Guid? assignedTo, int page, int pageSize,
        CancellationToken ct = default)
    {
        var q = Visible().AsNoTracking();
        if (status is not null) q = q.Where(t => t.Status == status);
        if (assignedTo is not null) q = q.Where(t => t.AssignedToStaffId == assignedTo);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(t => t.Title.ToLower().Contains(s) || t.Code.ToLower().Contains(s) || (t.AssignedToName != null && t.AssignedToName.ToLower().Contains(s)));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(t => t.Status == WorkTaskStatus.Completed).ThenBy(t => t.DueAt).Page(page, pageSize).ToListAsync(ct);
        return new PagedResult<WorkTask>(rows, total, page, pageSize);
    }

    public Task<int> CountOpenAsync(CancellationToken ct = default) => Visible().CountAsync(t => t.Status != WorkTaskStatus.Completed, ct);

    /// <summary>
    /// The user's open tasks: customer service first, then by deadline. People who assign tasks also see the ones nobody has
    /// yet, and can ask for everyone's; without a staff record of their own (the administrator) they always get everyone's.
    /// </summary>
    public async Task<TodoListDto> TodoAsync(bool everyone = false, int take = 50, CancellationToken ct = default)
    {
        var userId = user.UserId;
        var staffId = userId is null ? null : await db.StaffMembers.Where(s => s.UserId == userId).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var all = SeesAll && (everyone || staffId is null);
        var now = clock.LocalNow;
        var q = Visible().AsNoTracking().Where(t => t.Status != WorkTaskStatus.Completed && (t.Category != TaskCategory.Event || t.DueAt > now));
        if (!all) q = q.Where(t => t.AssignedToStaffId == null || t.AssignedToStaffId == staffId);
        var total = await q.CountAsync(ct);
        var overdue = await q.CountAsync(t => t.Category != TaskCategory.Event && t.DueAt <= now, ct);
        var items = await q.OrderByDescending(t => t.Category == TaskCategory.CustomerService).ThenBy(t => t.DueAt).ThenByDescending(t => t.Priority)
            .Take(take).ToListAsync(ct);
        return new TodoListDto(items, total, overdue, staffId, SeesAll && staffId is not null, all);
    }

    /// <summary>Assigns an unassigned task to the user. Locked, so two people can't both take it.</summary>
    public Task TakeAsync(Guid id, CancellationToken ct = default)
    {
        user.Demand("You don't have access to assign tasks.", Permissions.TasksManage);
        return db.RunExclusiveAsync("task-" + id, async () =>
        {
            var me = await db.StaffMembers.FirstOrDefaultAsync(s => s.UserId == user.UserId, ct)
                     ?? throw new DomainException("Your login has no staff record, so tasks can't be assigned to you.");
            var t = await Visible().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Task");
            t.Take(me.Id, me.FullName);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    /// <summary>
    /// Makes the booking's tasks match its services: adds one for each booked service that needs staff (such as an airport
    /// pickup) and removes open ones that are no longer needed. Queued only; the caller saves.
    /// </summary>
    public async Task SyncBookingAsync(Booking booking, CancellationToken ct = default)
    {
        var wanted = booking.Status == BookingStatus.Cancelled ? [] : booking.Services.Select(s => (Id: s.ServiceId, s.Quantity))
            .Concat(booking.PackageItems.Where(i => i.Kind == PackageItemKind.Service && i.SourceId is not null).Select(i => (Id: i.SourceId!.Value, i.Quantity)))
            .GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));
        var existing = await db.WorkTasks.Where(t => t.BookingId == booking.Id && t.ServiceId != null).ToListAsync(ct);
        foreach (var t in existing.Where(t => t.Status != WorkTaskStatus.Completed && !wanted.ContainsKey(t.ServiceId!.Value)))
        {
            db.WorkTasks.Remove(t);
            await NotifyAsync(t.AssignedToStaffId, booking.Status == BookingStatus.Cancelled ? "Booking cancelled, task removed" : "Task removed", t, ct);
        }
        var missing = wanted.Keys.Where(id => existing.All(t => t.ServiceId != id)).ToList();
        if (missing.Count == 0) return;

        // The arrival time isn't known yet, so the deadline is noon on the check-in day, or soon when the guest arrives today.
        var now = clock.LocalNow;
        var due = booking.Stay.CheckIn.ToDateTime(new TimeOnly(12, 0));
        if (due < now.AddHours(1)) due = now.Date.AddHours(now.Hour + 2);
        foreach (var s in await db.AdditionalServices.AsNoTracking().Where(s => missing.Contains(s.Id) && s.CreatesTask).ToListAsync(ct))
        {
            var what = wanted[s.Id] > 1 ? $"{wanted[s.Id]} x {s.Title}" : s.Title;
            var details = $"Booking #{booking.Code}, {booking.Guest.FullName}, {booking.Guest.Phone ?? booking.Guest.Email ?? "no contact details"}. "
                          + $"{booking.TotalGuests} guest(s), check-in {booking.Stay.CheckIn:dd MMM yyyy}. Confirm the exact time with the guest."
                          + (booking.SpecialRequest is null ? "" : $"\nGuest's request: {booking.SpecialRequest}");
            var task = new WorkTask(await codes.NextAsync("GVRT", 6, ct), Cut($"{what}: {booking.Guest.FullName}", 200), due.AddHours(-1), due, TaskPriority.High,
                TaskCategory.CustomerService, Cut(details, 4000), null, null,
                booking.Source == BookingSource.Online ? "Online booking" : Cut(user.ToActor().Name, 200), remindMinutesBefore: 24 * 60);
            task.LinkToBooking(booking.Id, s.Id);
            task.SetBranch(booking.BranchId);
            db.WorkTasks.Add(task);
        }
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    public Task<List<WorkTask>> ListBetweenAsync(DateTime from, DateTime to, CancellationToken ct = default) =>
        Visible().AsNoTracking().Where(t => t.StartAt < to && t.DueAt >= from).OrderBy(t => t.StartAt).ToListAsync(ct);

    public Task<WorkTask?> GetAsync(Guid id, CancellationToken ct = default) => Visible().AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task SaveAsync(TaskInput input, CancellationToken ct = default)
    {
        user.Demand("You don't have access to assign tasks.", Permissions.TasksManage);
        var existing = input.Id is null ? null
            : await db.WorkTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == input.Id, ct) ?? throw new NotFoundException("Task");
        var start = DateTime.SpecifyKind(input.StartAt, DateTimeKind.Unspecified);
        var due = DateTime.SpecifyKind(input.DueAt, DateTimeKind.Unspecified);
        WorkTask.EnsureNotInPast(start, due, clock.LocalNow, existing);
        string? assigneeName = null;
        Guid? branchId = null;
        // An administrator of any branch may have taken the task; others can still edit it.
        if (existing is not null && input.AssignedToStaffId is not null && input.AssignedToStaffId == existing.AssignedToStaffId)
            (assigneeName, branchId) = (existing.AssignedToName, existing.BranchId);
        else if (input.AssignedToStaffId is { } sid)
        {
            // Only staff of the user's own branch are found, unless the user is the administrator.
            var assignee = await db.StaffMembers.Where(s => s.Id == sid).Select(s => new { s.FullName, s.BranchId }).FirstOrDefaultAsync(ct)
                           ?? throw new DomainException("Choose someone from your branch for this task.");
            (assigneeName, branchId) = (assignee.FullName, assignee.BranchId);
        }
        // Work for a booking stays at the booking's branch.
        if (existing is { BookingId: not null, BranchId: not null })
        {
            if (branchId is not null && branchId != existing.BranchId)
                throw new DomainException("This task is for a booking at another branch. Choose someone from that branch.");
            branchId = existing.BranchId;
        }
        branchId ??= await branches.RequireAsync(input.BranchId, "the task", ct);
        if (input.Id is null)
        {
            var task = new WorkTask(await codes.NextAsync("GVRT", 6, ct), input.Title, start, due, input.Priority, input.Category,
                input.Details, input.AssignedToStaffId, assigneeName, user.DisplayName ?? user.UserName, user.UserId, input.RemindMinutesBefore);
            task.SetBranch(branchId);
            db.WorkTasks.Add(task);
            await NotifyAsync(task.AssignedToStaffId, "New task", task, ct);
        }
        else
        {
            var task = await db.WorkTasks.FirstOrDefaultAsync(t => t.Id == input.Id, ct) ?? throw new NotFoundException("Task");
            var (previous, old) = (task.AssignedToStaffId, (task.Title, task.StartAt, task.DueAt, task.Priority, task.Details));
            task.Update(input.Title, start, due, input.Priority, input.Category, input.Details, input.AssignedToStaffId, assigneeName, input.RemindMinutesBefore);
            task.SetBranch(branchId);
            if (previous != task.AssignedToStaffId)
            {
                await NotifyAsync(previous, "Task given to someone else", task, ct);
                await NotifyAsync(task.AssignedToStaffId, "New task", task, ct);
            }
            else if (old != (task.Title, task.StartAt, task.DueAt, task.Priority, task.Details))
                await NotifyAsync(task.AssignedToStaffId, "Task changed", task, ct);
        }
        await db.SaveChangesAsync(ct);
    }

    public static TaskInput ToInput(WorkTask t) => new()
    {
        Id = t.Id, Title = t.Title, StartAt = t.StartAt, DueAt = t.DueAt, Priority = t.Priority, Category = t.Category,
        AssignedToStaffId = t.AssignedToStaffId, BranchId = t.BranchId, Details = t.Details, RemindMinutesBefore = t.RemindMinutesBefore,
    };

    public Task CompleteAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, t => t.Complete(clock.UtcNow), "completed", ct);
    public Task ReopenAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, t => t.Reopen(), "reopened", ct);
    public Task StartAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, t => t.Start(), "started", ct);

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        user.Demand("You don't have access to delete tasks.", Permissions.TasksManage);
        var t = await db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return;
        db.WorkTasks.Remove(t);
        await NotifyAsync(t.AssignedToStaffId, "Task removed", t, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task MutateAsync(Guid id, Action<WorkTask> action, string verb, CancellationToken ct)
    {
        var t = await Visible().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Task");
        action(t);
        // The person who gave the task hears about its progress, and the assignee hears if someone else changed it.
        notifications.AddForUser(t.AssignedByUserId, NotificationKind.Task, $"Task {verb}: {t.Title}", $"By {user.ToActor().Name}", "admin/tasks");
        await NotifyAsync(t.AssignedToStaffId, $"Task {verb}", t, ct, skipUserId: t.AssignedByUserId);
        await db.SaveChangesAsync(ct);
    }

    private async Task NotifyAsync(Guid? staffId, string what, WorkTask task, CancellationToken ct, string? skipUserId = null)
    {
        if (staffId is not { } id) return;
        // Whichever branch they are in: an administrator may have taken the task.
        var userId = await db.StaffMembers.IgnoreQueryFilters().Where(s => s.Id == id).Select(s => s.UserId).FirstOrDefaultAsync(ct);
        if (userId is null || userId == skipUserId) return;
        notifications.AddForUser(userId, NotificationKind.Task, $"{what}: {task.Title}",
            $"{task.Priority} priority, due {task.DueAt:dd MMM, h:mm tt}. By {user.ToActor().Name}", "admin/tasks");
    }
}
