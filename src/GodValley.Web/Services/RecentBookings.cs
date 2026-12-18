namespace GodValley.Web.Services;

/// <summary>
/// Remembers bookings placed in this browser session. Booking numbers are sequential, so the confirmation
/// page only shows guest details to the person who just booked (or the signed-in owner).
/// </summary>
public sealed class RecentBookings
{
    private readonly HashSet<string> _codes = new(StringComparer.OrdinalIgnoreCase);
    public void Add(string code) => _codes.Add(code);
    public bool Contains(string code) => _codes.Contains(code);
}
