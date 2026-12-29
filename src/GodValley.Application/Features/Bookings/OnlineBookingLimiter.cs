using GodValley.Domain.Common;

namespace GodValley.Application.Features.Bookings;

/// <summary>What a guest can book on the website without paying. Staff have none of these limits.</summary>
public static class OnlineBookingLimits
{
    /// <summary>How long the rooms are held for staff to confirm the booking.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromHours(24);
    /// <summary>Bookings one guest (email, phone number or account) can have waiting to be confirmed.</summary>
    public const int OnHoldPerGuest = 3;
    /// <summary>Bookings from one network address in 24 hours. A household or office can share an address.</summary>
    public const int PerAddress = 5;
    public const int Rooms = 5;
    public const int Nights = 30;
}

/// <summary>
/// Counts recent website bookings per network address. Kept in memory, because the site runs as one instance and a restart may
/// start the count again.
/// </summary>
public sealed class OnlineBookingLimiter
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(24);
    private readonly List<(string Address, DateTime AtUtc)> recent = [];

    /// <summary>Without a known address nothing is counted, so visitors are never blocked together.</summary>
    public void EnsureAllowed(string? address, DateTime nowUtc)
    {
        if (address is null) return;
        lock (recent)
        {
            recent.RemoveAll(r => r.AtUtc <= nowUtc - Window);
            if (recent.Count(r => r.Address == address) >= OnlineBookingLimits.PerAddress)
                throw new DomainException("Too many bookings were made from your network today. Please contact us to book.");
        }
    }

    public void Record(string? address, DateTime nowUtc)
    {
        if (address is null) return;
        lock (recent) recent.Add((address, nowUtc));
    }
}
