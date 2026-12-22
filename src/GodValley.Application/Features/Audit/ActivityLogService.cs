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

    /// <summary>The history of one record and of the records inside it (for example an invoice and its lines).</summary>
    public async Task<IReadOnlyList<ActivityLogEntry>> ForRecordAsync(Guid id, CancellationToken ct = default) =>
        await db.ActivityLog.AsNoTracking().Where(e => e.SubjectId == id || e.ParentId == id)
            .OrderByDescending(e => e.AtUtc).Take(200).ToListAsync(ct);

    public async Task<IReadOnlyList<string>> ListSubjectsAsync(CancellationToken ct = default) =>
        await db.ActivityLog.AsNoTracking().Select(e => e.Subject).Distinct().OrderBy(s => s).ToListAsync(ct);
}
