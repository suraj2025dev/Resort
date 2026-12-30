using GodValley.Domain.Common;

namespace GodValley.Domain.Notifications;

/// <summary>A message in one staff user's notification panel, such as a new task or a kitchen ticket.</summary>
public class StaffNotification : Entity
{
    public string UserId { get; private set; } = "";
    public NotificationKind Kind { get; private set; }
    public string Title { get; private set; } = "";
    public string? Message { get; private set; }
    /// <summary>Page to open, relative to the site root (for example admin/tasks).</summary>
    public string? Link { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ReadAtUtc { get; private set; }

    private StaffNotification() { }

    public StaffNotification(string userId, NotificationKind kind, string title, string? message, string? link, DateTime nowUtc)
    {
        UserId = Guard.NotEmpty(userId, "User", 450);
        Kind = kind;
        Title = Trim(Guard.NotEmpty(title, "Title", 1000), 200)!;
        Message = Trim(message, 500);
        Link = link;
        CreatedAtUtc = nowUtc;
    }

    public void MarkRead(DateTime nowUtc) => ReadAtUtc ??= nowUtc;

    private static string? Trim(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Length <= max ? s : s[..(max - 1)] + "…";
}

public enum NotificationKind { General = 0, Task = 1, Ticket = 2, Order = 3, Booking = 4, TableReservation = 5, Room = 6, Account = 7, Stock = 8, Review = 9, Message = 10 }
