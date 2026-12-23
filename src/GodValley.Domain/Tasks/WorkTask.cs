using GodValley.Domain.Common;

namespace GodValley.Domain.Tasks;

/// <summary>A task or calendar event assigned to a staff member.</summary>
public class WorkTask : AggregateRoot, IBranchOwned
{
    public string Code { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string? Details { get; private set; }
    public DateTime StartAt { get; private set; }
    public DateTime DueAt { get; private set; }
    public TaskPriority Priority { get; private set; }
    public TaskCategory Category { get; private set; }
    public Guid? AssignedToStaffId { get; private set; }
    public string? AssignedToName { get; private set; }
    public string? AssignedByName { get; private set; }
    public string? AssignedByUserId { get; private set; }
    public WorkTaskStatus Status { get; private set; } = WorkTaskStatus.Pending;
    public DateTime? CompletedAtUtc { get; private set; }
    /// <summary>The branch the work is for: the assignee's, or the one chosen while nobody is assigned.</summary>
    public Guid? BranchId { get; private set; }

    private WorkTask() { }

    public WorkTask(string code, string title, DateTime startAt, DateTime dueAt, TaskPriority priority, TaskCategory category,
        string? details, Guid? assignedToStaffId, string? assignedToName, string? assignedByName, string? assignedByUserId = null)
    {
        Code = Guard.NotEmpty(code, "Code", 30);
        AssignedByName = assignedByName;
        AssignedByUserId = assignedByUserId;
        Update(title, startAt, dueAt, priority, category, details, assignedToStaffId, assignedToName);
    }

    public void Update(string title, DateTime startAt, DateTime dueAt, TaskPriority priority, TaskCategory category,
        string? details, Guid? assignedToStaffId, string? assignedToName)
    {
        Title = Guard.NotEmpty(title, "Title", 200);
        if (dueAt < startAt) throw new DomainException("Due date must be after the start date.");
        StartAt = startAt;
        DueAt = dueAt;
        Priority = priority;
        Category = category;
        Details = Guard.Optional(details, "Details", 4000);
        AssignedToStaffId = assignedToStaffId;
        AssignedToName = assignedToName;
    }

    public void SetBranch(Guid? branchId) => BranchId = branchId;

    public void Complete(DateTime nowUtc)
    {
        if (Status == WorkTaskStatus.Completed) return;
        Status = WorkTaskStatus.Completed;
        CompletedAtUtc = nowUtc;
    }

    public void Reopen()
    {
        Status = WorkTaskStatus.Pending;
        CompletedAtUtc = null;
    }

    public void Start()
    {
        if (Status == WorkTaskStatus.Pending) Status = WorkTaskStatus.InProgress;
    }
}

public enum TaskPriority { Low = 0, Medium = 1, High = 2 }

public enum TaskCategory { Task = 0, Event = 1, Personal = 2, Resort = 3 }

public enum WorkTaskStatus { Pending = 0, InProgress = 1, Completed = 2 }
