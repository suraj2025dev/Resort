using GodValley.Application.Abstractions;
using GodValley.Application.Features.Rooms;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Rooms;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Bookings;

/// <summary>Works out which physical rooms are free for a date range.</summary>
public class AvailabilityService(IAppDbContext db, IClock clock)
{
    private static readonly BookingStatus[] Holding = [BookingStatus.Pending, BookingStatus.Confirmed, BookingStatus.CheckedIn];

    /// <summary>
    /// Rooms free for the dates. The website passes <paramref name="online"/> and gets only the chosen branch's rooms; staff get
    /// every room when no branch is given.
    /// </summary>
    public async Task<IReadOnlyList<RoomAvailabilityDto>> SearchAsync(DateOnly checkIn, DateOnly checkOut, int adults = 1, int children = 0,
        Guid? branchId = null, bool online = false, CancellationToken ct = default)
    {
        StayPeriod.Create(checkIn, checkOut);
        var busy = await BusyUnitIdsAsync(checkIn, checkOut, null, ct);
        var types = await db.Rooms.AsNoTracking().Include(r => r.Units).ToListAsync(ct);
        return RoomOffer.From(types).Where(o => o.BranchId == branchId || (branchId is null && !online))
            .Select(o => new RoomAvailabilityDto(o.ToCard(), Free(o.Units, busy).Count())).ToList();
    }

    internal async Task<HashSet<Guid>> BusyUnitIdsAsync(DateOnly checkIn, DateOnly checkOut, Guid? ignoreBookingId, CancellationToken ct)
    {
        var today = clock.Today;
        // Every branch: a room is taken no matter whose booking holds it.
        var ids = await db.Bookings.IgnoreQueryFilters().AsNoTracking()
            .Where(b => Holding.Contains(b.Status) && b.Id != ignoreBookingId)
            // Guests who are still here after their check-out date hold the room for today too, until they are checked out.
            .Where(b => b.Stay.CheckIn < checkOut && (checkIn < b.Stay.CheckOut
                || (b.Status == BookingStatus.CheckedIn && b.Stay.CheckOut < today && checkIn <= today)))
            .SelectMany(b => b.Rooms.SelectMany(r => r.Units.Select(u => u.RoomUnitId)))
            .ToListAsync(ct);
        return ids.ToHashSet();
    }

    /// <summary>Picks free physical rooms for a booking line: ready rooms before ones being cleaned, lowest numbers first.</summary>
    internal static List<RoomUnit> Pick(IEnumerable<RoomUnit> units, HashSet<Guid> busy, int quantity) =>
        Free(units, busy).OrderBy(u => u.Status == RoomUnitStatus.Cleaning).ThenBy(u => u.RoomNumber).Take(quantity).ToList();

    private static IEnumerable<RoomUnit> Free(IEnumerable<RoomUnit> units, HashSet<Guid> busy) => units.Where(u => u.IsUsable && !busy.Contains(u.Id));
}
