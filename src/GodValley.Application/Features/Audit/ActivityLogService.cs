using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Audit;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Audit;

/// <summary>Reads the activity log: who created, changed or deleted which record, and when.</summary>
public class ActivityLogService(IAppDbContext db)
{
    public async Task<PagedResult<ActivityLogEntry>> ListAsync(string? search, string? subject, DateOnly? from, DateOnly? to,
        int page, int pageSize, CancellationToken ct = default)
    {
        var q = db.ActivityLog.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(subject)) q = q.Where(e => e.Subject == subject);
        // Dates are the resort's local days (UTC+5:45).
        var offset = TimeSpan.FromMinutes(345);
        if (from is not null) { var f = from.Value.ToDateTime(TimeOnly.MinValue) - offset; q = q.Where(e => e.AtUtc >= f); }
        if (to is not null) { var t = to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue) - offset; q = q.Where(e => e.AtUtc < t); }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(e => (e.Reference != null && e.Reference.ToLower().Contains(s)) || e.UserName.ToLower().Contains(s)
                             || (e.Details != null && e.Details.ToLower().Contains(s)));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(e => e.AtUtc).Page(page, pageSize).ToListAsync(ct);
        return new PagedResult<ActivityLogEntry>(rows, total, page, pageSize);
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
