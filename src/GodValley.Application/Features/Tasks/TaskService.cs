using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
using GodValley.Application.Features.Notifications;
using GodValley.Domain.Common;
using GodValley.Domain.Notifications;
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
    [StringLength(4000)] public string? Details { get; set; }
}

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

    public Task<List<WorkTask>> ListBetweenAsync(DateTime from, DateTime to, CancellationToken ct = default) =>
        Visible().AsNoTracking().Where(t => t.StartAt < to && t.DueAt >= from).OrderBy(t => t.StartAt).ToListAsync(ct);

    public Task<WorkTask?> GetAsync(Guid id, CancellationToken ct = default) => Visible().AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task SaveAsync(TaskInput input, CancellationToken ct = default)
    {
        user.Demand("You don't have access to assign tasks.", Permissions.TasksManage);
        string? assigneeName = null;
        Guid? branchId = null;
        if (input.AssignedToStaffId is { } sid)
        {
            // Only staff of the user's own branch are found, unless the user is the administrator.
            var assignee = await db.StaffMembers.Where(s => s.Id == sid).Select(s => new { s.FullName, s.BranchId }).FirstOrDefaultAsync(ct)
                           ?? throw new DomainException("Choose someone from your branch for this task.");
            (assigneeName, branchId) = (assignee.FullName, assignee.BranchId);
        }
        branchId ??= await branches.RequireAsync(input.BranchId, "the task", ct);
        var start = DateTime.SpecifyKind(input.StartAt, DateTimeKind.Unspecified);
        var due = DateTime.SpecifyKind(input.DueAt, DateTimeKind.Unspecified);
        if (input.Id is null)
        {
            var task = new WorkTask(await codes.NextAsync("GVRT", 6, ct), input.Title, start, due, input.Priority, input.Category,
                input.Details, input.AssignedToStaffId, assigneeName, user.DisplayName ?? user.UserName, user.UserId);
            task.SetBranch(branchId);
            db.WorkTasks.Add(task);
            await NotifyAsync(task.AssignedToStaffId, "New task", task, ct);
        }
        else
        {
            var task = await db.WorkTasks.FirstOrDefaultAsync(t => t.Id == input.Id, ct) ?? throw new NotFoundException("Task");
            var (previous, old) = (task.AssignedToStaffId, (task.Title, task.StartAt, task.DueAt, task.Priority, task.Details));
            task.Update(input.Title, start, due, input.Priority, input.Category, input.Details, input.AssignedToStaffId, assigneeName);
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
        AssignedToStaffId = t.AssignedToStaffId, BranchId = t.BranchId, Details = t.Details,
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
        var userId = await db.StaffMembers.Where(s => s.Id == id).Select(s => s.UserId).FirstOrDefaultAsync(ct);
        if (userId is null || userId == skipUserId) return;
        notifications.AddForUser(userId, NotificationKind.Task, $"{what}: {task.Title}",
            $"{task.Priority} priority, due {task.DueAt:dd MMM, h:mm tt}. By {user.ToActor().Name}", "admin/tasks");
    }
}
