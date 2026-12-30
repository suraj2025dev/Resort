using GodValley.Application.Abstractions;
using GodValley.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Notifications;

/// <summary>
/// Creates and reads staff notifications. The Add methods only queue the notification; it is stored by the caller's
/// SaveChanges, together with the change it is about. Nobody is notified of their own action.
/// </summary>
public class NotificationService(IAppDbContext db, IIdentityService identity, IRoleAccess access, IStaffBranches staffBranches, ICurrentUser user, IClock clock)
{
    public void AddForUser(string? userId, NotificationKind kind, string title, string? message = null, string? link = null)
    {
        if (userId is null || userId == user.UserId) return;
        db.StaffNotifications.Add(new StaffNotification(userId, kind, title, message, link, clock.UtcNow));
    }

    /// <summary>
    /// Notifies everyone who has the permission, from their role or personally, and who works at the branch the news is about; administrators hear about
    /// every branch. News that is not about a branch, such as a customer's message, goes to all of them with <paramref name="everyBranch"/>. With <paramref name="skipRolesWith"/>, roles that also have that
    /// permission are left out (managers can see the kitchen board without being told about each ticket). Someone given the permission personally
    /// is always told, and someone it was revoked from never. <paramref name="everyBranch"/> is for news that belongs to no branch.
    /// </summary>
    public async Task AddForPermissionAsync(string permission, Guid? branchId, NotificationKind kind, string title, string? message = null, string? link = null,
        string? skipRolesWith = null, bool everyBranch = false, CancellationToken ct = default)
    {
        var roles = access.StaffRoles
            .Where(r => access.Allows([r], permission) && (skipRolesWith is null || !access.Allows([r], skipRolesWith))).ToList();
        var recipients = roles.Count == 0 ? [] : (await identity.ListUserIdsInRolesAsync(roles, ct)).ToHashSet();
        var extras = access.UsersWithExtra(permission);
        if (extras.Count > 0) recipients.UnionWith((await identity.ListUserIdsInRolesAsync(access.StaffRoles, ct)).Intersect(extras));
        recipients.ExceptWith(access.UsersWithRevoked(permission));
        if (recipients.Count == 0) return;
        var admins = staffBranches.InUse ? (await identity.ListUserIdsInRolesAsync([Roles.Admin], ct)).ToHashSet() : [];
        foreach (var id in recipients)
            if (everyBranch || !staffBranches.InUse || staffBranches.BranchOf(id) == branchId || admins.Contains(id)) AddForUser(id, kind, title, message, link);
    }

    public async Task<(int Unread, IReadOnlyList<StaffNotification> Items)> ListMineAsync(int take, bool unreadOnly = false, CancellationToken ct = default)
    {
        var mine = db.StaffNotifications.AsNoTracking().Where(n => n.UserId == user.UserId);
        var unread = await mine.CountAsync(n => n.ReadAtUtc == null, ct);
        var items = await mine.Where(n => !unreadOnly || n.ReadAtUtc == null).OrderByDescending(n => n.CreatedAtUtc).Take(take).ToListAsync(ct);
        return (unread, items);
    }

    public async Task MarkReadAsync(Guid id, CancellationToken ct = default)
    {
        var n = await db.StaffNotifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == user.UserId, ct);
        if (n is null) return;
        n.MarkRead(clock.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkAllReadAsync(CancellationToken ct = default)
    {
        foreach (var n in await db.StaffNotifications.Where(x => x.UserId == user.UserId && x.ReadAtUtc == null).ToListAsync(ct))
            n.MarkRead(clock.UtcNow);
        await db.SaveChangesAsync(ct);
    }
}
