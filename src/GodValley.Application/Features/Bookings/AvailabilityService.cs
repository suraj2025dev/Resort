using GodValley.Application.Abstractions;
using GodValley.Application.Features.Rooms;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Rooms;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Bookings;

/// <summary>Works out which physical rooms are free for a date range.</summary>
public class AvailabilityService(IAppDbContext db)
{
    private static readonly BookingStatus[] Holding = [BookingStatus.Pending, BookingStatus.Confirmed, BookingStatus.CheckedIn];

    public async Task<IReadOnlyList<RoomAvailabilityDto>> SearchAsync(DateOnly checkIn, DateOnly checkOut, int adults = 1, int children = 0,
        CancellationToken ct = default)
    {
        StayPeriod.Create(checkIn, checkOut);
        var busy = await BusyUnitIdsAsync(checkIn, checkOut, null, ct);
        var rooms = await db.Rooms.AsNoTracking().Include(r => r.Units)
            .Where(r => r.IsActive).OrderBy(r => r.RatePerNight).ThenBy(r => r.Name).ToListAsync(ct);
        return rooms
            .Select(r => new RoomAvailabilityDto(RoomService.ToCard(r),
                r.Units.Count(u => (u.Status == RoomUnitStatus.InService || u.Status == RoomUnitStatus.Cleaning) && !busy.Contains(u.Id))))
            .ToList();
    }

    public async Task<int> FreeCountAsync(Guid roomId, DateOnly checkIn, DateOnly checkOut, CancellationToken ct = default)
    {
        var busy = await BusyUnitIdsAsync(checkIn, checkOut, null, ct);
        return await db.Rooms.Where(r => r.Id == roomId)
            .SelectMany(r => r.Units).CountAsync(u => (u.Status == RoomUnitStatus.InService || u.Status == RoomUnitStatus.Cleaning) && !busy.Contains(u.Id), ct);
    }

    internal async Task<HashSet<Guid>> BusyUnitIdsAsync(DateOnly checkIn, DateOnly checkOut, Guid? ignoreBookingId, CancellationToken ct)
    {
        var ids = await db.Bookings.AsNoTracking()
            .Where(b => Holding.Contains(b.Status) && b.Id != ignoreBookingId)
            .Where(b => b.Stay.CheckIn < checkOut && checkIn < b.Stay.CheckOut)
            .SelectMany(b => b.Rooms.SelectMany(r => r.Units.Select(u => u.RoomUnitId)))
            .ToListAsync(ct);
        return ids.ToHashSet();
    }

    /// <summary>Picks free physical rooms for a booking line, lowest room numbers first.</summary>
    internal static List<RoomUnit> Pick(Room room, HashSet<Guid> busy, int quantity) =>
        room.Units.Where(u => (u.Status == RoomUnitStatus.InService || u.Status == RoomUnitStatus.Cleaning) && !busy.Contains(u.Id))
            .OrderBy(u => u.Status == RoomUnitStatus.Cleaning).ThenBy(u => u.RoomNumber).Take(quantity).ToList();
}
