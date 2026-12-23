using GodValley.Application.Abstractions;
using GodValley.Application.Features.Notifications;
using GodValley.Domain.Notifications;
using GodValley.Domain.Tasks;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Tasks;

/// <summary>Tells staff about tasks whose deadline is near or has passed. Runs in the background, without a signed-in user.</summary>
public class TaskReminderService(IAppDbContext db, NotificationService notifications, IClock clock)
{
    /// <summary>Sends each reminder and each overdue notice once. Returns how many tasks it handled.</summary>
    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        var now = clock.LocalNow;
        var tasks = await db.WorkTasks.Where(t => t.Status != WorkTaskStatus.Completed
                && ((t.DueAt > now && t.RemindMinutesBefore > 0 && t.ReminderSentAtUtc == null && t.DueAt <= now.AddMinutes(t.RemindMinutesBefore))
                    || (t.DueAt <= now && t.OverdueNotifiedAtUtc == null && t.Category != TaskCategory.Event)))
            .OrderByDescending(t => t.Category == TaskCategory.CustomerService).ThenBy(t => t.DueAt).Take(200).ToListAsync(ct);
        if (tasks.Count == 0) return 0;

        var staffIds = tasks.Where(t => t.AssignedToStaffId != null).Select(t => t.AssignedToStaffId!.Value).Distinct().ToList();
        var logins = await db.StaffMembers.Where(s => staffIds.Contains(s.Id) && s.UserId != null).ToDictionaryAsync(s => s.Id, s => s.UserId!, ct);
        foreach (var t in tasks)
        {
            var overdue = t.DueAt <= now;
            var assignee = t.AssignedToStaffId is { } id ? logins.GetValueOrDefault(id) : null;
            var title = $"{(overdue ? "Overdue" : "Due soon")}: {t.Title}";
            var message = $"{(t.Category == TaskCategory.CustomerService ? "Customer service, " : "")}{t.Priority} priority, due {t.DueAt:dd MMM, h:mm tt}. "
                          + (t.AssignedToName is null ? "Not assigned to anyone yet." : $"Assigned to {t.AssignedToName}.");

            if (assignee is not null) notifications.AddForUser(assignee, NotificationKind.Task, title, message, "admin");
            // Whoever gave the task hears when it is late, or when the assignee has no login to be reached on.
            if (t.AssignedByUserId is not null && t.AssignedByUserId != assignee && (overdue || assignee is null))
                notifications.AddForUser(t.AssignedByUserId, NotificationKind.Task, title, message, "admin/tasks");
            else if (assignee is null && t.AssignedByUserId is null)
                await notifications.AddForPermissionAsync(Permissions.TasksManage, t.BranchId, NotificationKind.Task, title, message, "admin", ct: ct);

            if (overdue) t.MarkOverdueNotified(clock.UtcNow);
            else t.MarkReminded(clock.UtcNow);
        }
        await db.SaveChangesAsync(ct);
        return tasks.Count;
    }
}
