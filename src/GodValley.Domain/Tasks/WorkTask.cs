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
    /// <summary>How long before the deadline the assignee is reminded. 0 means no reminder.</summary>
    public int RemindMinutesBefore { get; private set; } = DefaultReminder;
    public DateTime? ReminderSentAtUtc { get; private set; }
    public DateTime? OverdueNotifiedAtUtc { get; private set; }
    /// <summary>The booking and booked service this task was made for, such as an airport pickup.</summary>
    public Guid? BookingId { get; private set; }
    public Guid? ServiceId { get; private set; }

    public const int DefaultReminder = 60;

    private WorkTask() { }

    public WorkTask(string code, string title, DateTime startAt, DateTime dueAt, TaskPriority priority, TaskCategory category,
        string? details, Guid? assignedToStaffId, string? assignedToName, string? assignedByName, string? assignedByUserId = null,
        int remindMinutesBefore = DefaultReminder)
    {
        Code = Guard.NotEmpty(code, "Code", 30);
        AssignedByName = assignedByName;
        AssignedByUserId = assignedByUserId;
        Update(title, startAt, dueAt, priority, category, details, assignedToStaffId, assignedToName, remindMinutesBefore);
    }

    public void Update(string title, DateTime startAt, DateTime dueAt, TaskPriority priority, TaskCategory category,
        string? details, Guid? assignedToStaffId, string? assignedToName, int remindMinutesBefore = DefaultReminder)
    {
        Title = Guard.NotEmpty(title, "Title", 200);
        if (dueAt < startAt) throw new DomainException("Due date must be after the start date.");
        if (remindMinutesBefore is < 0 or > 60 * 24 * 30) throw new DomainException("The reminder can be at most 30 days before the deadline.");
        // A new deadline or a new person needs its own reminder.
        if (dueAt != DueAt || remindMinutesBefore != RemindMinutesBefore || assignedToStaffId != AssignedToStaffId)
            (ReminderSentAtUtc, OverdueNotifiedAtUtc) = (null, null);
        RemindMinutesBefore = remindMinutesBefore;
        StartAt = startAt;
        DueAt = dueAt;
        Priority = priority;
        Category = category;
        Details = Guard.Optional(details, "Details", 4000);
        AssignedToStaffId = assignedToStaffId;
        AssignedToName = assignedToName;
    }

    public void SetBranch(Guid? branchId) => BranchId = branchId;

    /// <summary>
    /// Stops new tasks and events from being planned in the past: they start today or later and end after now. Dates that an
    /// edit leaves as they were are not checked, so a late task can still be changed.
    /// </summary>
    public static void EnsureNotInPast(DateTime startAt, DateTime dueAt, DateTime localNow, WorkTask? existing = null)
    {
        if (startAt.Date < localNow.Date && startAt != existing?.StartAt)
            throw new DomainException("The start date can't be in the past. Choose today or a later date.");
        if (dueAt <= localNow && dueAt != existing?.DueAt)
            throw new DomainException("The end time has already passed. Choose a later time.");
    }

    /// <summary>Marks the task as belonging to a service on a booking, so it follows changes to that booking.</summary>
    public void LinkToBooking(Guid bookingId, Guid serviceId) => (BookingId, ServiceId) = (bookingId, serviceId);

    /// <summary>A staff member takes a task nobody has yet.</summary>
    public void Take(Guid staffId, string staffName)
    {
        if (Status == WorkTaskStatus.Completed) throw new DomainException("This task is already completed.");
        if (AssignedToStaffId is not null) throw new DomainException($"This task is already assigned to {AssignedToName}.");
        AssignedToStaffId = staffId;
        AssignedToName = staffName;
        // The reminder may have gone to the managers before anyone had the task.
        ReminderSentAtUtc = null;
    }

    /// <summary>Puts the task back for someone else to take.</summary>
    public void Release()
    {
        AssignedToStaffId = null;
        AssignedToName = null;
        ReminderSentAtUtc = null;
    }

    public bool IsOverdue(DateTime localNow) => Status != WorkTaskStatus.Completed && Category != TaskCategory.Event && DueAt <= localNow;

    public void MarkReminded(DateTime nowUtc) => ReminderSentAtUtc = nowUtc;
    public void MarkOverdueNotified(DateTime nowUtc) => OverdueNotifiedAtUtc = nowUtc;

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

public enum TaskCategory { Task = 0, Event = 1, Personal = 2, Resort = 3, CustomerService = 4 }

public enum WorkTaskStatus { Pending = 0, InProgress = 1, Completed = 2 }
