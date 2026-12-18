using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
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
    [StringLength(4000)] public string? Details { get; set; }
}

public class TaskService(IAppDbContext db, ICodeGenerator codes, ICurrentUser user, IClock clock)
{
    public async Task<PagedResult<WorkTask>> ListAsync(string? search, WorkTaskStatus? status, Guid? assignedTo, int page, int pageSize,
        CancellationToken ct = default)
    {
        var q = db.WorkTasks.AsNoTracking();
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

    public Task<int> CountOpenAsync(CancellationToken ct = default) => db.WorkTasks.CountAsync(t => t.Status != WorkTaskStatus.Completed, ct);

    public Task<List<WorkTask>> ListBetweenAsync(DateTime from, DateTime to, CancellationToken ct = default) =>
        db.WorkTasks.AsNoTracking().Where(t => t.StartAt < to && t.DueAt >= from).OrderBy(t => t.StartAt).ToListAsync(ct);

    public Task<WorkTask?> GetAsync(Guid id, CancellationToken ct = default) => db.WorkTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task SaveAsync(TaskInput input, CancellationToken ct = default)
    {
        string? assigneeName = null;
        if (input.AssignedToStaffId is { } sid)
            assigneeName = await db.StaffMembers.Where(s => s.Id == sid).Select(s => s.FullName).FirstOrDefaultAsync(ct);
        var start = DateTime.SpecifyKind(input.StartAt, DateTimeKind.Unspecified);
        var due = DateTime.SpecifyKind(input.DueAt, DateTimeKind.Unspecified);
        if (input.Id is null)
        {
            db.WorkTasks.Add(new WorkTask(await codes.NextAsync("GVRT", 6, ct), input.Title, start, due, input.Priority, input.Category,
                input.Details, input.AssignedToStaffId, assigneeName, user.DisplayName ?? user.UserName));
        }
        else
        {
            var task = await db.WorkTasks.FirstOrDefaultAsync(t => t.Id == input.Id, ct) ?? throw new NotFoundException("Task");
            task.Update(input.Title, start, due, input.Priority, input.Category, input.Details, input.AssignedToStaffId, assigneeName);
        }
        await db.SaveChangesAsync(ct);
    }

    public static TaskInput ToInput(WorkTask t) => new()
    {
        Id = t.Id, Title = t.Title, StartAt = t.StartAt, DueAt = t.DueAt, Priority = t.Priority, Category = t.Category,
        AssignedToStaffId = t.AssignedToStaffId, Details = t.Details,
    };

    public Task CompleteAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, t => t.Complete(clock.UtcNow), ct);
    public Task ReopenAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, t => t.Reopen(), ct);
    public Task StartAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, t => t.Start(), ct);

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var t = await db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return;
        db.WorkTasks.Remove(t);
        await db.SaveChangesAsync(ct);
    }

    private async Task MutateAsync(Guid id, Action<WorkTask> action, CancellationToken ct)
    {
        var t = await db.WorkTasks.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Task");
        action(t);
        await db.SaveChangesAsync(ct);
    }
}
