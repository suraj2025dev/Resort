using GodValley.Domain.Audit;

namespace GodValley.Application.Features.Audit;

/// <summary>What to look for in the activity log. Everything left empty matches all records.</summary>
/// <param name="Person">The login that did it, or <see cref="NotStaff"/>.</param>
/// <param name="DepartmentId">The department of the staff member who did it.</param>
/// <param name="From">First day, in the resort's local time.</param>
/// <param name="To">Last day, in the resort's local time.</param>
public sealed record ActivityLogFilter(string? Search = null, string? Subject = null, ActivityAction? Action = null, string? Person = null,
    Guid? DepartmentId = null, Guid? BranchId = null, DateOnly? From = null, DateOnly? To = null)
{
    /// <summary>Value of <see cref="Person"/> for everything not done by staff: customers, guests and background work.</summary>
    public const string NotStaff = "not-staff";

    // The resort's local days (UTC+5:45).
    private static readonly TimeSpan Offset = TimeSpan.FromMinutes(345);

    /// <summary>Narrows down the log.</summary>
    /// <param name="staff">Logins of all staff; needed when <see cref="Person"/> is <see cref="NotStaff"/>.</param>
    /// <param name="department">Logins in the chosen department; needed with <see cref="DepartmentId"/>.</param>
    public IQueryable<ActivityLogEntry> Apply(IQueryable<ActivityLogEntry> q, IReadOnlyCollection<string> staff, IReadOnlyCollection<string> department)
    {
        if (!string.IsNullOrWhiteSpace(Subject)) q = q.Where(e => e.Subject == Subject);
        if (Action is not null) q = q.Where(e => e.Action == Action);
        if (BranchId is not null) q = q.Where(e => e.BranchId == BranchId);
        if (DepartmentId is not null) q = q.Where(e => e.UserId != null && department.Contains(e.UserId));
        if (Person == NotStaff) q = q.Where(e => e.UserId == null || !staff.Contains(e.UserId));
        else if (!string.IsNullOrWhiteSpace(Person)) q = q.Where(e => e.UserId == Person);
        if (From is not null) { var f = StartUtc(From.Value); q = q.Where(e => e.AtUtc >= f); }
        if (To is not null) { var t = StartUtc(To.Value.AddDays(1)); q = q.Where(e => e.AtUtc < t); }
        // Every word has to appear somewhere, so "invoice sita void" finds the invoices Sita voided.
        foreach (var word in (Search ?? "").ToLower().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            q = q.Where(e => (e.Reference != null && e.Reference.ToLower().Contains(word)) || e.UserName.ToLower().Contains(word)
                             || e.Subject.ToLower().Contains(word) || (e.Details != null && e.Details.ToLower().Contains(word)));
        return q;
    }

    private static DateTime StartUtc(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) - Offset;
}

/// <summary>A staff member who appears in the activity log.</summary>
public sealed record ActivityPersonDto(string UserId, string Name, string? Department);
