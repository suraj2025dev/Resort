using GodValley.Domain.Common;
using GodValley.Domain.Tasks;

namespace GodValley.Domain.Tests;

public class WorkTaskTests
{
    private static readonly DateTime Due = new(2026, 1, 10, 12, 0, 0);
    private static readonly DateTime Now = new(2026, 1, 9, 0, 0, 0, DateTimeKind.Utc);

    private static WorkTask Make(Guid? staff = null, TaskCategory category = TaskCategory.CustomerService) =>
        new("T1", "Airport pickup", Due.AddHours(-1), Due, TaskPriority.High, category, null, staff, staff is null ? null : "Ram", "Admin");

    [Fact]
    public void A_new_deadline_gets_its_own_reminder_but_other_edits_do_not()
    {
        var staff = Guid.NewGuid();
        var t = Make(staff);
        t.MarkReminded(Now);
        t.MarkOverdueNotified(Now);

        t.Update("Pickup at 11", t.StartAt, Due, TaskPriority.Low, t.Category, "Gate 2", staff, "Ram");
        Assert.NotNull(t.ReminderSentAtUtc);
        Assert.NotNull(t.OverdueNotifiedAtUtc);

        t.Update("Pickup at 11", t.StartAt, Due.AddHours(2), TaskPriority.Low, t.Category, "Gate 2", staff, "Ram");
        Assert.Null(t.ReminderSentAtUtc);
        Assert.Null(t.OverdueNotifiedAtUtc);
    }

    [Fact]
    public void Only_a_free_open_task_can_be_taken()
    {
        var t = Make();
        t.MarkReminded(Now);
        t.Take(Guid.NewGuid(), "Sita");
        Assert.Equal("Sita", t.AssignedToName);
        Assert.Null(t.ReminderSentAtUtc);
        Assert.Throws<DomainException>(() => t.Take(Guid.NewGuid(), "Hari"));

        var done = Make();
        done.Complete(Now);
        Assert.Throws<DomainException>(() => done.Take(Guid.NewGuid(), "Hari"));
    }

    [Fact]
    public void New_dates_cannot_be_in_the_past()
    {
        var now = new DateTime(2026, 1, 10, 14, 30, 0);
        WorkTask.EnsureNotInPast(now.Date.AddHours(9), now.AddHours(1), now); // started this morning, still open
        Assert.Throws<DomainException>(() => WorkTask.EnsureNotInPast(now.AddDays(-1), now.AddHours(1), now));
        Assert.Throws<DomainException>(() => WorkTask.EnsureNotInPast(now.Date.AddHours(9), now.AddMinutes(-1), now));
    }

    [Fact]
    public void A_late_task_keeps_its_dates_but_cannot_move_to_other_past_dates()
    {
        var t = Make();
        var now = Due.AddDays(3);
        WorkTask.EnsureNotInPast(t.StartAt, t.DueAt, now, t);
        WorkTask.EnsureNotInPast(t.StartAt, now.AddHours(2), now, t);
        Assert.Throws<DomainException>(() => WorkTask.EnsureNotInPast(t.StartAt, t.DueAt.AddDays(1), now, t));
        Assert.Throws<DomainException>(() => WorkTask.EnsureNotInPast(t.StartAt.AddDays(-1), t.DueAt, now, t));
    }

    [Fact]
    public void Completed_tasks_and_past_events_are_not_overdue()
    {
        var t = Make();
        Assert.False(t.IsOverdue(Due.AddMinutes(-1)));
        Assert.True(t.IsOverdue(Due));
        t.Complete(Now);
        Assert.False(t.IsOverdue(Due.AddDays(1)));
        Assert.False(Make(category: TaskCategory.Event).IsOverdue(Due.AddDays(1)));
    }
}
