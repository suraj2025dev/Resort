using GodValley.Domain.Common;

namespace GodValley.Domain.Audit;

/// <summary>
/// One recorded change: who did what to which record, and when. Written automatically by the persistence
/// layer for every create, change and delete, so actions such as voiding an invoice can always be traced.
/// </summary>
public class ActivityLogEntry : Entity
{
    public DateTime AtUtc { get; private set; }
    public string? UserId { get; private set; }
    /// <summary>Who did it, as shown at the time (full name or username). "System" for website guests and background work.</summary>
    public string UserName { get; private set; } = "";
    public ActivityAction Action { get; private set; }
    /// <summary>The kind of record, for example "Invoice" or "Booking".</summary>
    public string Subject { get; private set; } = "";
    public Guid SubjectId { get; private set; }
    /// <summary>A readable label for the record, such as the invoice or booking number.</summary>
    public string? Reference { get; private set; }
    /// <summary>The changed values, for example "Status: Paid → Void".</summary>
    public string? Details { get; private set; }
    /// <summary>The record this one belongs to (for example the invoice of an invoice line), so history can be shown together.</summary>
    public Guid? ParentId { get; private set; }

    /// <summary>The branch the record belongs to. Null for what the whole resort shares, such as the menu.</summary>
    public Guid? BranchId { get; private set; }

    private ActivityLogEntry() { }

    public ActivityLogEntry(DateTime atUtc, string? userId, string userName, ActivityAction action, string subject, Guid subjectId,
        string? reference, string? details, Guid? parentId, Guid? branchId = null)
    {
        AtUtc = atUtc;
        UserId = userId;
        UserName = Trim(userName, 200) ?? "System";
        Action = action;
        Subject = Trim(subject, 100) ?? "";
        SubjectId = subjectId;
        Reference = Trim(reference, 200);
        Details = Trim(details, 4000);
        ParentId = parentId;
        BranchId = branchId;
    }

    private static string? Trim(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..(max - 1)] + "…";
}

public enum ActivityAction { Created = 0, Updated = 1, Deleted = 2 }
