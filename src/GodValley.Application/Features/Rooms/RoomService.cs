using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Rooms;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Rooms;

/// <summary>A room type (rate, occupancy, photos) with how many rooms of that type are ready.</summary>
public sealed record RoomCardDto(Guid Id, string Code, string Name, string? Tagline, string? Description,
    decimal RatePerNight, int MaxAdults, int MaxChildren, string? BedInfo, string? Size, IReadOnlyList<string> Amenities,
    IReadOnlyList<string> Images, int UnitCount, bool IsActive, bool IsFeatured)
{
    public string? CoverImage => Images.FirstOrDefault();
    public int MaxGuests => MaxAdults + MaxChildren;
}

/// <summary>A physical room. Occupancy is Occupied, Booked, Available, Cleaning, Maintenance or Out of order.</summary>
public sealed record RoomUnitRowDto(Guid UnitId, Guid RoomId, string RoomNumber, string? Floor, string RoomType, int MaxAdults,
    int MaxChildren, string? Phone, IReadOnlyList<string> Amenities, decimal Rate, RoomUnitStatus UnitStatus, string Occupancy,
    string? GuestName, Guid? BookingId, DateOnly? From, DateOnly? Until);

public class RoomService(IAppDbContext db, IClock clock)
{
    private static readonly BookingStatus[] Active = [BookingStatus.Pending, BookingStatus.Confirmed, BookingStatus.CheckedIn];

    public async Task<IReadOnlyList<RoomCardDto>> ListAsync(bool activeOnly, CancellationToken ct = default)
    {
        var rooms = await db.Rooms.AsNoTracking().Include(r => r.Units)
            .Where(r => !activeOnly || r.IsActive)
            .OrderBy(r => r.RatePerNight).ThenBy(r => r.Name)
            .ToListAsync(ct);
        return rooms.Select(ToCard).ToList();
    }

    public async Task<RoomCardDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var room = await db.Rooms.AsNoTracking().Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == id, ct);
        return room is null ? null : ToCard(room);
    }

    public static RoomCardDto ToCard(Room r) => new(r.Id, r.Code, r.Name, r.Tagline, r.Description,
        r.RatePerNight, r.MaxAdults, r.MaxChildren, r.BedInfo, r.Size, r.Amenities, r.Images,
        r.Units.Count(u => u.Status is RoomUnitStatus.InService or RoomUnitStatus.Cleaning), r.IsActive, r.IsFeatured);

    /// <summary>
    /// Every physical room with what is happening in it (for the admin Rooms screen). A checked-in stay makes the room
    /// Occupied; a pending or confirmed booking from today on makes it Booked (the nearest one is shown).
    /// </summary>
    public async Task<IReadOnlyList<RoomUnitRowDto>> ListUnitsAsync(string? filter, string? search, CancellationToken ct = default)
    {
        var today = clock.Today;
        var stays = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.CheckedIn
                        || ((b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed) && b.Stay.CheckOut > today))
            .Include(b => b.Rooms).ThenInclude(r => r.Units)
            .ToListAsync(ct);
        var byUnit = stays
            .SelectMany(b => b.Rooms.SelectMany(r => r.Units).Select(u => (u.RoomUnitId, Booking: b)))
            .GroupBy(x => x.RoomUnitId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Booking)
                .OrderByDescending(b => b.Status == BookingStatus.CheckedIn).ThenBy(b => b.Stay.CheckIn).First());

        var rooms = await db.Rooms.AsNoTracking().Include(r => r.Units).ToListAsync(ct);
        var rows = rooms.SelectMany(r => r.Units.Select(u =>
            {
                byUnit.TryGetValue(u.Id, out var b);
                var occupancy = b?.Status == BookingStatus.CheckedIn ? "Occupied"
                    : u.Status != RoomUnitStatus.InService ? Fmt(u.Status)
                    : b is not null ? "Booked" : "Available";
                return new RoomUnitRowDto(u.Id, r.Id, u.RoomNumber, u.Floor, r.Name, r.MaxAdults, r.MaxChildren, u.PhoneExtension,
                    r.Amenities, r.RatePerNight, u.Status, occupancy, b?.Guest.FullName, b?.Id, b?.Stay.CheckIn, b?.Stay.CheckOut);
            }))
            .OrderBy(r => r.RoomNumber).ToList();

        if (filter == "booked")
        {
            // One row per booking and room, so a room that is occupied now and booked again later shows both.
            var units = rooms.SelectMany(r => r.Units.Select(u => (Room: r, Unit: u))).ToDictionary(x => x.Unit.Id);
            rows = stays
                .SelectMany(b => b.Rooms.SelectMany(r => r.Units).Where(u => units.ContainsKey(u.RoomUnitId)).Select(u => (b, x: units[u.RoomUnitId])))
                .OrderBy(p => p.b.Status == BookingStatus.CheckedIn ? 0 : 1).ThenBy(p => p.b.Stay.CheckIn).ThenBy(p => p.x.Unit.RoomNumber)
                .Select(p => new RoomUnitRowDto(p.x.Unit.Id, p.x.Room.Id, p.x.Unit.RoomNumber, p.x.Unit.Floor, p.x.Room.Name, p.x.Room.MaxAdults,
                    p.x.Room.MaxChildren, p.x.Unit.PhoneExtension, p.x.Room.Amenities, p.x.Room.RatePerNight, p.x.Unit.Status,
                    p.b.Status == BookingStatus.CheckedIn ? "Occupied" : "Booked", p.b.Guest.FullName, p.b.Id, p.b.Stay.CheckIn, p.b.Stay.CheckOut))
                .ToList();
        }

        rows = filter switch
        {
            "available" => rows.Where(r => r.Occupancy == "Available").ToList(),
            "occupied" => rows.Where(r => r.Occupancy == "Occupied").ToList(),
            "housekeeping" => rows.Where(r => r.UnitStatus != RoomUnitStatus.InService).ToList(),
            _ => rows,
        };
        if (!string.IsNullOrWhiteSpace(search))
            rows = rows.Where(r => r.RoomNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                                   || r.RoomType.Contains(search, StringComparison.OrdinalIgnoreCase)
                                   || r.GuestName?.Contains(search, StringComparison.OrdinalIgnoreCase) == true).ToList();
        return rows;
    }

    private static string Fmt(RoomUnitStatus s) => s switch
    {
        RoomUnitStatus.Cleaning => "Cleaning",
        RoomUnitStatus.Maintenance => "Maintenance",
        RoomUnitStatus.OutOfOrder => "Out of order",
        _ => "Available",
    };

    public async Task<Guid> SaveAsync(RoomInput input, CancellationToken ct = default)
    {
        if (await db.Rooms.AnyAsync(r => r.Code == input.Code.Trim().ToUpper() && r.Id != input.Id, ct))
            throw new DomainException($"Room type code {input.Code} is already used.");
        Room room;
        if (input.Id is null)
        {
            room = new Room(input.Code, input.Name, input.RatePerNight, input.MaxAdults, input.MaxChildren);
            db.Rooms.Add(room);
        }
        else
        {
            room = await db.Rooms.Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == input.Id, ct) ?? throw new NotFoundException("Room");
        }
        room.UpdateDetails(input.Name, input.RatePerNight, input.MaxAdults, input.MaxChildren, input.Tagline,
            input.Description, input.BedInfo, input.Size);
        room.SetAmenities(SplitLines(input.Amenities));
        room.SetImages(input.Images);
        room.SetVisibility(input.IsActive, input.IsFeatured);
        await db.SaveChangesAsync(ct);
        return room.Id;
    }

    public async Task<RoomInput> GetInputAsync(Guid id, CancellationToken ct = default)
    {
        var r = await db.Rooms.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Room");
        return new RoomInput
        {
            Id = r.Id, Code = r.Code, Name = r.Name, RatePerNight = r.RatePerNight, MaxAdults = r.MaxAdults,
            MaxChildren = r.MaxChildren, Tagline = r.Tagline, Description = r.Description, BedInfo = r.BedInfo, Size = r.Size,
            Amenities = string.Join(Environment.NewLine, r.Amenities), Images = r.Images.ToList(), IsActive = r.IsActive,
            IsFeatured = r.IsFeatured,
        };
    }

    public async Task AddUnitAsync(Guid roomId, string roomNumber, string? phone, string? floor, CancellationToken ct = default)
    {
        var number = roomNumber.Trim().ToUpperInvariant();
        var taken = await db.Rooms.AnyAsync(r => r.Units.Any(u => u.RoomNumber == number), ct);
        if (taken) throw new DomainException($"Room number {number} is already used.");
        var room = await db.Rooms.Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == roomId, ct) ?? throw new NotFoundException("Room");
        room.AddUnit(number, phone, floor);
        await db.SaveChangesAsync(ct);
    }

    public async Task SetUnitStatusAsync(Guid roomId, Guid unitId, RoomUnitStatus status, CancellationToken ct = default)
    {
        var room = await db.Rooms.Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == roomId, ct) ?? throw new NotFoundException("Room");
        room.SetUnitStatus(unitId, status);
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveUnitAsync(Guid roomId, Guid unitId, CancellationToken ct = default)
    {
        var used = await db.Bookings.AnyAsync(b => b.Rooms.Any(r => r.Units.Any(u => u.RoomUnitId == unitId)), ct);
        if (used) throw new DomainException("This room has bookings. Set it to Maintenance or Out of order instead of deleting it.");
        var room = await db.Rooms.Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == roomId, ct) ?? throw new NotFoundException("Room");
        room.RemoveUnit(unitId);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Deletes a room type that has never been booked, together with its rooms.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Bookings.AnyAsync(b => b.Rooms.Any(r => r.RoomId == id), ct))
            throw new DomainException("This room type has bookings. Untick \"Show on website\" to hide it instead.");
        var room = await db.Rooms.Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (room is null) return;
        db.Rooms.Remove(room);
        await db.SaveChangesAsync(ct);
    }

    internal static IEnumerable<string> SplitLines(string? text) =>
        (text ?? "").Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public class RoomInput
{
    public Guid? Id { get; set; }
    [Required, StringLength(20)] public string Code { get; set; } = "";
    [Required, StringLength(150)] public string Name { get; set; } = "";
    [Range(1, 10_000_000)] public decimal RatePerNight { get; set; } = 5000;
    [Range(1, 20)] public int MaxAdults { get; set; } = 2;
    [Range(0, 20)] public int MaxChildren { get; set; } = 1;
    [StringLength(200)] public string? Tagline { get; set; }
    public string? Description { get; set; }
    public string? BedInfo { get; set; }
    public string? Size { get; set; }
    /// <summary>One amenity per line.</summary>
    public string? Amenities { get; set; }
    public List<string> Images { get; set; } = [];
    public bool IsActive { get; set; } = true;
    public bool IsFeatured { get; set; }
}
