using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Audit;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Audit;

/// <summary>Reads the activity log: who created, changed or deleted which record, and when.</summary>
public class ActivityLogService(IAppDbContext db, IIdentityService identity, IRoleAccess access)
{
    public async Task<PagedResult<ActivityLogEntry>> ListAsync(ActivityLogFilter filter, int page, int pageSize, CancellationToken ct = default)
    {
        var staff = filter.Person == ActivityLogFilter.NotStaff ? await StaffLoginsAsync(ct) : [];
        // Someone who moved to another branch still belongs to their department for what they did here. Only the logins are read
        // from other branches; the log itself stays limited to the viewer's branch.
        var department = filter.DepartmentId is { } id
            ? await db.StaffMembers.IgnoreQueryFilters().Where(s => s.DepartmentId == id && s.UserId != null).Select(s => s.UserId!).ToListAsync(ct)
            : [];
        var q = filter.Apply(db.ActivityLog.AsNoTracking(), staff, department);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id).Page(page, pageSize).ToListAsync(ct);
        return new PagedResult<ActivityLogEntry>(rows, total, page, pageSize);
    }

    /// <summary>The staff who appear in the part of the log the viewer may see, by name, with the department they are in now.</summary>
    public async Task<IReadOnlyList<ActivityPersonDto>> ListStaffAsync(CancellationToken ct = default)
    {
        var staff = await StaffLoginsAsync(ct);
        var seen = await db.ActivityLog.AsNoTracking().Where(e => e.UserId != null && staff.Contains(e.UserId))
            .GroupBy(e => e.UserId!).Select(g => new { UserId = g.Key, Name = g.OrderByDescending(e => e.AtUtc).Select(e => e.UserName).First() })
            .ToListAsync(ct);
        var ids = seen.Select(x => x.UserId).ToList();
        var departments = (await db.StaffMembers.IgnoreQueryFilters().AsNoTracking().Where(s => s.UserId != null && ids.Contains(s.UserId))
            .Select(s => new { UserId = s.UserId!, s.Department!.Title }).ToListAsync(ct)).ToLookup(s => s.UserId, s => (string?)s.Title);
        return seen.Select(x => new ActivityPersonDto(x.UserId, x.Name, departments[x.UserId].FirstOrDefault()))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Everyone with a staff record, plus logins with a staff role but no record, such as the first administrator.</summary>
    private async Task<List<string>> StaffLoginsAsync(CancellationToken ct)
    {
        var recorded = await db.StaffMembers.IgnoreQueryFilters().Where(s => s.UserId != null).Select(s => s.UserId!).ToListAsync(ct);
        return recorded.Union(await identity.ListUserIdsInRolesAsync(access.StaffRoles, ct)).ToList();
    }

    /// <summary>
    /// Everything that happened to an invoice from the first dish or booking to the payment: the invoice with the order(s) and
    /// booking it settles, so each step shows the user who did it and not only the cashier.
    /// </summary>
    public async Task<IReadOnlyList<ActivityLogEntry>> ForInvoiceAsync(Guid id, CancellationToken ct = default)
    {
        var invoice = await db.Invoices.AsNoTracking().Where(i => i.Id == id).Select(i => new { i.BookingId, i.FoodOrderId }).FirstOrDefaultAsync(ct);
        if (invoice?.BookingId is { } bookingId) return await ForBookingAsync(bookingId, ct);
        return invoice?.FoodOrderId is { } orderId ? await ForOrderAsync(orderId, ct) : await ForRecordsAsync([id], ct);
    }

    /// <summary>History of a food order together with its bill.</summary>
    public async Task<IReadOnlyList<ActivityLogEntry>> ForOrderAsync(Guid id, CancellationToken ct = default)
    {
        var invoices = await db.Invoices.AsNoTracking().Where(i => i.FoodOrderId == id).Select(i => i.Id).ToListAsync(ct);
        return await ForRecordsAsync([id, .. invoices], ct);
    }

    /// <summary>History of a booking together with its room-service orders and bills.</summary>
    public async Task<IReadOnlyList<ActivityLogEntry>> ForBookingAsync(Guid id, CancellationToken ct = default)
    {
        var orders = await db.FoodOrders.AsNoTracking().Where(o => o.BookingId == id).Select(o => o.Id).ToListAsync(ct);
        var invoices = await db.Invoices.AsNoTracking().Where(i => i.BookingId == id).Select(i => i.Id).ToListAsync(ct);
        return await ForRecordsAsync([id, .. orders, .. invoices], ct);
    }

    private async Task<IReadOnlyList<ActivityLogEntry>> ForRecordsAsync(List<Guid> ids, CancellationToken ct) =>
        await db.ActivityLog.AsNoTracking().Where(e => ids.Contains(e.SubjectId) || (e.ParentId != null && ids.Contains(e.ParentId.Value)))
            .OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id).Take(500).ToListAsync(ct);

    public async Task<IReadOnlyList<string>> ListSubjectsAsync(CancellationToken ct = default) =>
        await db.ActivityLog.AsNoTracking().Select(e => e.Subject).Distinct().OrderBy(s => s).ToListAsync(ct);
}
