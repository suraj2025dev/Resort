using GodValley.Application.Abstractions;
using GodValley.Application.Common;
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
        var holds = await HoldsAsync(checkIn, checkOut, null, ct);
        var types = await db.Rooms.AsNoTracking().Include(r => r.Units).ToListAsync(ct);
        return RoomOffer.From(types).Where(o => o.BranchId == branchId || (branchId is null && !online))
            .Select(o =>
            {
                var states = o.Units.Where(u => u.IsUsable).Select(u => holds.GetValueOrDefault(u.Id)).ToList();
                return new RoomAvailabilityDto(o.ToCard(), states.Count(s => s == HoldState.Free))
                {
                    ReservedRooms = states.Count(s => s == HoldState.Reserved), OnHoldRooms = states.Count(s => s == HoldState.OnHold),
                };
            }).ToList();
    }

    /// <summary>What is left of each room card for every night from a date on, to mark reserved nights on the website.</summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<RoomNightDto>>> NightsAsync(IReadOnlyCollection<RoomCardDto> cards, DateOnly from,
        int nights, CancellationToken ct = default)
    {
        var unitIds = cards.SelectMany(c => c.UnitIds).ToList();
        var units = await db.Rooms.AsNoTracking().SelectMany(r => r.Units).Where(u => unitIds.Contains(u.Id)).ToListAsync(ct);
        var usable = units.Where(u => u.IsUsable).Select(u => u.Id).ToHashSet();
        var holds = (await Overlapping(from, from.AddDays(nights), null)
            .SelectMany(b => b.Rooms.SelectMany(r => r.Units.Select(u => new { u.RoomUnitId, b.Status, b.Stay.CheckIn, b.Stay.CheckOut })))
            .Where(x => unitIds.Contains(x.RoomUnitId)).ToListAsync(ct)).ToLookup(x => x.RoomUnitId);
        var today = clock.Today;

        return cards.ToDictionary(c => c.Id, c =>
        {
            var offered = c.UnitIds.Where(usable.Contains).ToList();
            return (IReadOnlyList<RoomNightDto>)Enumerable.Range(0, nights).Select(from.AddDays).Select(night =>
            {
                var states = offered.Select(id => holds[id]
                    .Where(h => h.CheckIn <= night && (night < h.CheckOut || (h.Status == BookingStatus.CheckedIn && h.CheckOut < today && night <= today)))
                    .Select(h => StateOf(h.Status)).DefaultIfEmpty(HoldState.Free).Max()).ToList();
                return new RoomNightDto(night, states.Count(s => s == HoldState.Free), states.Count, states.Count == 0 ? null : states.Min());
            }).ToList();
        });
    }

    internal async Task<HashSet<Guid>> BusyUnitIdsAsync(DateOnly checkIn, DateOnly checkOut, Guid? ignoreBookingId, CancellationToken ct) =>
        (await HoldsAsync(checkIn, checkOut, ignoreBookingId, ct)).Keys.ToHashSet();

    /// <summary>The rooms that are taken on any of these nights, and whether that is confirmed.</summary>
    private async Task<Dictionary<Guid, HoldState>> HoldsAsync(DateOnly checkIn, DateOnly checkOut, Guid? ignoreBookingId, CancellationToken ct)
    {
        var rows = await Overlapping(checkIn, checkOut, ignoreBookingId)
            .SelectMany(b => b.Rooms.SelectMany(r => r.Units.Select(u => new { u.RoomUnitId, b.Status }))).ToListAsync(ct);
        return rows.GroupBy(x => x.RoomUnitId).ToDictionary(g => g.Key, g => g.Max(x => StateOf(x.Status)));
    }

    private static HoldState StateOf(BookingStatus status) => status == BookingStatus.Pending ? HoldState.OnHold : HoldState.Reserved;

    private IQueryable<Booking> Overlapping(DateOnly checkIn, DateOnly checkOut, Guid? ignoreBookingId)
    {
        var today = clock.Today;
        // Every branch: a room is taken no matter whose booking holds it.
        return db.Bookings.IgnoreQueryFilters().AsNoTracking()
            .Where(b => Holding.Contains(b.Status) && b.Id != ignoreBookingId)
            // Guests who are still here after their check-out date hold the room for today too, until they are checked out.
            .Where(b => b.Stay.CheckIn < checkOut && (checkIn < b.Stay.CheckOut
                || (b.Status == BookingStatus.CheckedIn && b.Stay.CheckOut < today && checkIn <= today)));
    }

    /// <summary>Picks free physical rooms for a booking line: ready rooms before ones being cleaned, lowest numbers first.</summary>
    internal static List<RoomUnit> Pick(IEnumerable<RoomUnit> units, HashSet<Guid> busy, int quantity) =>
        Free(units, busy).OrderBy(u => u.Status == RoomUnitStatus.Cleaning).ThenBy(u => u.RoomNumber).Take(quantity).ToList();

    private static IEnumerable<RoomUnit> Free(IEnumerable<RoomUnit> units, HashSet<Guid> busy) => units.Where(u => u.IsUsable && !busy.Contains(u.Id));
}
