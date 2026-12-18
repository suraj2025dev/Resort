using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Rooms;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Rooms;

public sealed record RoomCardDto(Guid Id, string Code, string Name, Guid RoomTypeId, string RoomType, string? Tagline, string? Description,
    decimal RatePerNight, int MaxAdults, int MaxChildren, string? BedInfo, string? Size, IReadOnlyList<string> Amenities,
    IReadOnlyList<string> Images, int UnitCount, bool IsActive, bool IsFeatured, int DisplayOrder)
{
    public string? CoverImage => Images.FirstOrDefault();
    public int MaxGuests => MaxAdults + MaxChildren;
}

public sealed record RoomUnitRowDto(Guid UnitId, Guid RoomId, string RoomNumber, string RoomName, string RoomType, int MaxAdults,
    int MaxChildren, string? Phone, IReadOnlyList<string> Amenities, decimal Rate, RoomUnitStatus UnitStatus, string Occupancy);

public class RoomService(IAppDbContext db, IClock clock)
{
    private static readonly BookingStatus[] Active = [BookingStatus.Pending, BookingStatus.Confirmed, BookingStatus.CheckedIn];

    public async Task<IReadOnlyList<RoomCardDto>> ListAsync(bool activeOnly, Guid? roomTypeId = null, CancellationToken ct = default)
    {
        var rooms = await db.Rooms.AsNoTracking().Include(r => r.RoomType).Include(r => r.Units)
            .Where(r => !activeOnly || r.IsActive)
            .Where(r => roomTypeId == null || r.RoomTypeId == roomTypeId)
            .OrderBy(r => r.DisplayOrder).ThenBy(r => r.RatePerNight)
            .ToListAsync(ct);
        return rooms.Select(ToCard).ToList();
    }

    public async Task<RoomCardDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var room = await db.Rooms.AsNoTracking().Include(r => r.RoomType).Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == id, ct);
        return room is null ? null : ToCard(room);
    }

    public static RoomCardDto ToCard(Room r) => new(r.Id, r.Code, r.Name, r.RoomTypeId, r.RoomType?.Title ?? "", r.Tagline, r.Description,
        r.RatePerNight, r.MaxAdults, r.MaxChildren, r.BedInfo, r.Size, r.Amenities, r.Images,
        r.Units.Count(u => u.Status == RoomUnitStatus.InService), r.IsActive, r.IsFeatured, r.DisplayOrder);

    /// <summary>Every physical room with what is happening in it today (for the admin Rooms screen).</summary>
    public async Task<IReadOnlyList<RoomUnitRowDto>> ListUnitsAsync(string? filter, string? search, CancellationToken ct = default)
    {
        var today = clock.Today;
        var occupied = await db.Bookings.AsNoTracking()
            .Where(b => Active.Contains(b.Status) && b.Stay.CheckIn <= today && today < b.Stay.CheckOut)
            .SelectMany(b => b.Rooms.SelectMany(r => r.Units.Select(u => new { u.RoomUnitId, b.Status })))
            .ToListAsync(ct);
        var occupiedMap = occupied.GroupBy(o => o.RoomUnitId).ToDictionary(g => g.Key, g => g.First().Status);

        var rooms = await db.Rooms.AsNoTracking().Include(r => r.RoomType).Include(r => r.Units).ToListAsync(ct);
        var rows = rooms.SelectMany(r => r.Units.Select(u => new RoomUnitRowDto(u.Id, r.Id, u.RoomNumber, r.Name, r.RoomType?.Title ?? "",
                r.MaxAdults, r.MaxChildren, u.PhoneExtension, r.Amenities, r.RatePerNight, u.Status,
                u.Status != RoomUnitStatus.InService ? u.Status.ToString()
                : occupiedMap.TryGetValue(u.Id, out var s) ? (s == BookingStatus.CheckedIn ? "Occupied" : "Booked") : "Available")))
            .OrderBy(r => r.RoomNumber).ToList();

        rows = filter switch
        {
            "available" => rows.Where(r => r.Occupancy == "Available").ToList(),
            "booked" => rows.Where(r => r.Occupancy is "Booked" or "Occupied").ToList(),
            _ => rows,
        };
        if (!string.IsNullOrWhiteSpace(search))
            rows = rows.Where(r => r.RoomNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                                   || r.RoomName.Contains(search, StringComparison.OrdinalIgnoreCase)
                                   || r.RoomType.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        return rows;
    }

    public async Task<Guid> SaveAsync(RoomInput input, CancellationToken ct = default)
    {
        if (await db.Rooms.AnyAsync(r => r.Code == input.Code.Trim().ToUpper() && r.Id != input.Id, ct))
            throw new DomainException($"Room code {input.Code} is already used.");
        Room room;
        if (input.Id is null)
        {
            room = new Room(input.Code, input.Name, input.RoomTypeId, input.RatePerNight, input.MaxAdults, input.MaxChildren);
            db.Rooms.Add(room);
        }
        else
        {
            room = await db.Rooms.Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == input.Id, ct) ?? throw new NotFoundException("Room");
        }
        room.UpdateDetails(input.Name, input.RoomTypeId, input.RatePerNight, input.MaxAdults, input.MaxChildren, input.Tagline,
            input.Description, input.BedInfo, input.Size);
        room.SetAmenities(SplitLines(input.Amenities));
        room.SetImages(input.Images);
        room.SetVisibility(input.IsActive, input.IsFeatured, input.DisplayOrder);
        await db.SaveChangesAsync(ct);
        return room.Id;
    }

    public async Task<RoomInput> GetInputAsync(Guid id, CancellationToken ct = default)
    {
        var r = await db.Rooms.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Room");
        return new RoomInput
        {
            Id = r.Id, Code = r.Code, Name = r.Name, RoomTypeId = r.RoomTypeId, RatePerNight = r.RatePerNight, MaxAdults = r.MaxAdults,
            MaxChildren = r.MaxChildren, Tagline = r.Tagline, Description = r.Description, BedInfo = r.BedInfo, Size = r.Size,
            Amenities = string.Join(Environment.NewLine, r.Amenities), Images = r.Images.ToList(), IsActive = r.IsActive,
            IsFeatured = r.IsFeatured, DisplayOrder = r.DisplayOrder,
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

    public Task<List<RoomType>> ListTypesAsync(CancellationToken ct = default) =>
        db.RoomTypes.AsNoTracking().OrderBy(t => t.Title).ToListAsync(ct);

    public async Task SaveTypeAsync(Guid? id, string code, string title, CancellationToken ct = default)
    {
        if (await db.RoomTypes.AnyAsync(t => t.Code == code.Trim().ToUpper() && t.Id != id, ct))
            throw new DomainException($"Code {code} is already used.");
        if (id is null) db.RoomTypes.Add(new RoomType(code, title));
        else (await db.RoomTypes.FirstAsync(t => t.Id == id, ct)).Update(code, title);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteTypeAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Rooms.AnyAsync(r => r.RoomTypeId == id, ct)) throw new DomainException("This room type is used by rooms.");
        var t = await db.RoomTypes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return;
        db.RoomTypes.Remove(t);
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
    [Required] public Guid RoomTypeId { get; set; }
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
    public int DisplayOrder { get; set; }
}
