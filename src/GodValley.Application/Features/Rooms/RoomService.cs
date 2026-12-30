using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Application.Features.Branches;
using GodValley.Domain.Packages;
using GodValley.Domain.Rooms;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Rooms;

/// <summary>A room type: heading and code only, with how many rooms have it.</summary>
public sealed record RoomTypeDto(Guid Id, string Code, string Name, int RoomCount);

/// <summary>
/// What guests choose from: the rooms of one type and branch that share price and occupancy, shown as one card.
/// <paramref name="Id"/> is one of those rooms and stands for "a room like this one" in links and booking requests.
/// </summary>
public sealed record RoomCardDto(Guid Id, Guid RoomTypeId, string Code, string Name, string? Tagline, string? Description,
    decimal RatePerNight, int MaxAdults, int MaxChildren, string? BedInfo, string? Size, IReadOnlyList<string> Amenities,
    IReadOnlyList<string> Images, IReadOnlyList<Guid> UnitIds, bool IsFeatured)
{
    public Guid? BranchId { get; init; }
    /// <summary>The location to show guests. Only set when there are several to tell apart.</summary>
    public string? BranchName { get; init; }
    /// <summary>First photo, or a view of the resort while the room has none.</summary>
    public string CoverImage => Images.FirstOrDefault() ?? "/images/site/valley.jpg";
    public int MaxGuests => MaxAdults + MaxChildren;
    /// <summary>True when the id is this card, one of its rooms, or its room type.</summary>
    public bool Matches(Guid id) => UnitIds.Contains(id) || RoomTypeId == id;
}

/// <summary>Rooms of one type and branch with the same price and occupancy, so any free one can be given to the guest.</summary>
internal sealed record RoomOffer(Room Type, IReadOnlyList<RoomUnit> Units)
{
    public static IReadOnlyList<RoomOffer> From(IEnumerable<Room> types) =>
        types.SelectMany(t => t.Units.Where(u => u.IsActive)
                .GroupBy(u => (u.BranchId, u.RatePerNight, u.MaxAdults, u.MaxChildren))
                .Select(g => new RoomOffer(t, g.OrderBy(u => u.RoomNumber, StringComparer.Ordinal).ToList())))
            .OrderBy(o => o.Units[0].RatePerNight).ThenBy(o => o.Type.Name).ToList();

    public Guid? BranchId => Units[0].BranchId;

    public RoomCardDto ToCard(string? branchName = null)
    {
        // Show the most complete room of the group: photos first, then a description.
        var u = Units.OrderByDescending(x => x.Images.Count > 0).ThenByDescending(x => x.Description is not null).First();
        return new RoomCardDto(Units[0].Id, Type.Id, Type.Code, Type.Name, u.Tagline, u.Description, u.RatePerNight, u.MaxAdults, u.MaxChildren,
            u.BedInfo, u.Size, u.Amenities, u.Images, Units.Select(x => x.Id).ToList(), Units.Any(x => x.IsFeatured))
        {
            BranchId = BranchId, BranchName = branchName,
        };
    }
}

/// <summary>A physical room. Occupancy is Occupied, Reserved, On hold, Available, Cleaning, Maintenance or Out of order.</summary>
public sealed record RoomUnitRowDto(Guid UnitId, Guid RoomId, string RoomNumber, string? Floor, string RoomType, int MaxAdults,
    int MaxChildren, string? Phone, IReadOnlyList<string> Amenities, decimal Rate, RoomUnitStatus UnitStatus, string Occupancy,
    string? GuestName, Guid? BookingId, DateOnly? From, DateOnly? Until, string? Photo, bool IsActive)
{
    public string? BranchName { get; init; }
}

public class RoomService(IAppDbContext db, IClock clock, ICurrentUser user, BranchService branches)
{
    /// <summary>Rooms offered to guests at the locations on the website, cheapest first.</summary>
    public async Task<IReadOnlyList<RoomCardDto>> ListOffersAsync(CancellationToken ct = default)
    {
        var locations = await branches.ListForRoomsAsync(ct);
        return RoomOffer.From(await db.Rooms.AsNoTracking().Include(r => r.Units).ToListAsync(ct))
            .Where(o => locations.Count == 0 ? o.BranchId is null : locations.Any(l => l.Id == o.BranchId))
            .Select(o => o.ToCard(locations.Count > 1 ? locations.First(l => l.Id == o.BranchId).Name : null)).ToList();
    }

    /// <summary>
    /// Every physical room with what is happening in it (for the admin Rooms screen). A checked-in stay makes the room
    /// Occupied; a confirmed booking from today on makes it Reserved,
    /// and one that staff have not confirmed yet On hold (the nearest one is shown).
    /// </summary>
    public async Task<IReadOnlyList<RoomUnitRowDto>> ListUnitsAsync(string? filter, string? search, Guid? branchId = null, CancellationToken ct = default)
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

        var rooms = await db.Rooms.AsNoTracking().Include(r => r.Units.Where(u => branchId == null || u.BranchId == branchId)).ToListAsync(ct);
        var names = await db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Title, ct);
        string? BranchOf(RoomUnit u) => u.BranchId is { } id ? names.GetValueOrDefault(id) : null;
        var rows = rooms.SelectMany(r => r.Units.Select(u =>
            {
                byUnit.TryGetValue(u.Id, out var b);
                var occupancy = b?.Status == BookingStatus.CheckedIn ? "Occupied"
                    : u.Status != RoomUnitStatus.InService ? Fmt(u.Status)
                    : b is not null ? Fmt(b.Status) : "Available";
                return Row(r, u, occupancy, b, BranchOf(u));
            }))
            .OrderBy(r => r.RoomNumber).ToList();

        if (filter == "booked")
        {
            // One row per booking and room, so a room that is occupied now and booked again later shows both.
            var units = rooms.SelectMany(r => r.Units.Select(u => (Room: r, Unit: u))).ToDictionary(x => x.Unit.Id);
            rows = stays
                .SelectMany(b => b.Rooms.SelectMany(r => r.Units).Where(u => units.ContainsKey(u.RoomUnitId)).Select(u => (b, x: units[u.RoomUnitId])))
                .OrderBy(p => p.b.Status == BookingStatus.CheckedIn ? 0 : 1).ThenBy(p => p.b.Stay.CheckIn).ThenBy(p => p.x.Unit.RoomNumber)
                .Select(p => Row(p.x.Room, p.x.Unit, Fmt(p.b.Status), p.b, BranchOf(p.x.Unit)))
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
                                   || r.BranchName?.Contains(search, StringComparison.OrdinalIgnoreCase) == true
                                   || r.GuestName?.Contains(search, StringComparison.OrdinalIgnoreCase) == true).ToList();
        return rows;
    }

    private static RoomUnitRowDto Row(Room type, RoomUnit u, string occupancy, Booking? b, string? branch) => new(u.Id, type.Id, u.RoomNumber, u.Floor, type.Name,
        u.MaxAdults, u.MaxChildren, u.PhoneExtension, u.Amenities, u.RatePerNight, u.Status, occupancy, b?.Guest.FullName, b?.Id, b?.Stay.CheckIn,
        b?.Stay.CheckOut, u.Images.FirstOrDefault(), u.IsActive) { BranchName = branch };

    private static string Fmt(BookingStatus s) => s switch
    {
        BookingStatus.CheckedIn => "Occupied",
        BookingStatus.Pending => "On hold",
        _ => "Reserved",
    };

    private static string Fmt(RoomUnitStatus s) => s switch
    {
        RoomUnitStatus.Cleaning => "Cleaning",
        RoomUnitStatus.Maintenance => "Maintenance",
        RoomUnitStatus.OutOfOrder => "Out of order",
        _ => "Available",
    };

    // Room types (settings) ---------------------------------------------------

    public Task<List<RoomTypeDto>> ListTypesAsync(CancellationToken ct = default) =>
        db.Rooms.AsNoTracking().OrderBy(r => r.Name).Select(r => new RoomTypeDto(r.Id, r.Code, r.Name, r.Units.Count)).ToListAsync(ct);

    public async Task SaveTypeAsync(Guid? id, string code, string name, CancellationToken ct = default)
    {
        user.Demand("You don't have access to change room types.", Permissions.SettingsManage);
        var c = code.Trim().ToUpperInvariant();
        if (await db.Rooms.AnyAsync(r => r.Code == c && r.Id != id, ct)) throw new DomainException($"Room type code {c} is already used.");
        if (id is null) db.Rooms.Add(new Room(code, name));
        else (await db.Rooms.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Room type")).Update(code, name);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteTypeAsync(Guid id, CancellationToken ct = default)
    {
        user.Demand("You don't have access to change room types.", Permissions.SettingsManage);
        // Rooms of every branch count, also those the user can't see.
        var type = await db.Rooms.IgnoreQueryFilters().Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (type is null) return;
        if (type.Units.Count > 0)
            throw new DomainException($"{type.Units.Count} room(s) have the type {type.Name}, counting all branches. Delete them or change their type first.");
        if (await db.Packages.AnyAsync(p => p.Items.Any(i => i.Kind == PackageItemKind.Room && i.SourceId == id), ct))
            throw new DomainException($"A package includes {type.Name}. Take it out of the package first.");
        db.Rooms.Remove(type);
        await db.SaveChangesAsync(ct);
    }

    // Rooms ------------------------------------------------------------------

    /// <summary>Creates a room, or changes its details. Bookings already made keep the price they were made with.</summary>
    public async Task SaveRoomAsync(RoomInput input, CancellationToken ct = default)
    {
        user.Demand(DeniedRooms, Permissions.RoomsManage);
        var number = input.RoomNumber.Trim().ToUpperInvariant();
        var branchId = await branches.RequireAsync(input.BranchId, "the room", ct);
        if (await db.Rooms.AnyAsync(r => r.Units.Any(u => u.RoomNumber == number && u.BranchId == branchId && u.Id != input.Id), ct))
            throw new DomainException($"Room number {number} is already used{(branchId is null ? "" : " at this branch")}.");
        if (input.Id is { } existing && await db.Rooms.AnyAsync(r => r.Units.Any(u => u.Id == existing && u.BranchId != null && u.BranchId != branchId), ct)
            && await db.Bookings.AnyAsync(b => (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.CheckedIn)
                                              && b.Rooms.Any(r => r.Units.Any(u => u.RoomUnitId == existing)), ct))
            throw new DomainException("This room has open bookings at its current branch. Finish or cancel them before moving it to another branch.");
        var type = await db.Rooms.Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == input.RoomTypeId, ct)
                   ?? throw new DomainException("Choose a room type.");
        var details = new RoomDetails(input.RatePerNight, input.MaxAdults, input.MaxChildren)
        {
            BranchId = branchId, Tagline = input.Tagline, Description = input.Description, BedInfo = input.BedInfo, Size = input.Size,
            Amenities = SplitLines(input.Amenities), Images = input.Images, IsActive = input.IsActive, IsFeatured = input.IsFeatured,
        };
        if (input.Id is not { } id) type.AddUnit(number, input.Phone, input.Floor, details);
        else
        {
            var current = await LoadTypeOfAsync(id, ct);
            if (current.Id != type.Id) current.MoveUnitTo(id, type);
            type.UpdateUnit(id, number, input.Phone, input.Floor, details);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<RoomInput> GetRoomInputAsync(Guid unitId, CancellationToken ct = default)
    {
        var u = await db.Rooms.AsNoTracking().SelectMany(r => r.Units).FirstOrDefaultAsync(x => x.Id == unitId, ct) ?? throw new NotFoundException("Room");
        return new RoomInput
        {
            Id = u.Id, BranchId = u.BranchId, RoomTypeId = u.RoomId, RoomNumber = u.RoomNumber, Phone = u.PhoneExtension, Floor = u.Floor, RatePerNight = u.RatePerNight,
            MaxAdults = u.MaxAdults, MaxChildren = u.MaxChildren, Tagline = u.Tagline, Description = u.Description, BedInfo = u.BedInfo, Size = u.Size,
            Amenities = string.Join(Environment.NewLine, u.Amenities), Images = u.Images.ToList(), IsActive = u.IsActive, IsFeatured = u.IsFeatured,
        };
    }

    public async Task SetUnitStatusAsync(Guid unitId, RoomUnitStatus status, CancellationToken ct = default)
    {
        user.Demand("You don't have access to change the room status.", Permissions.RoomsStatus);
        (await LoadTypeOfAsync(unitId, ct)).SetUnitStatus(unitId, status);
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveRoomAsync(Guid unitId, CancellationToken ct = default)
    {
        user.Demand(DeniedRooms, Permissions.RoomsManage);
        var type = await LoadTypeOfAsync(unitId, ct);
        if (await db.Bookings.IgnoreQueryFilters().AnyAsync(b => b.Rooms.Any(r => r.Units.Any(u => u.RoomUnitId == unitId)), ct))
            throw new DomainException("This room has bookings. Set it to Maintenance or Out of order instead of deleting it.");
        type.RemoveUnit(unitId);
        await db.SaveChangesAsync(ct);
    }

    private const string DeniedRooms = "You don't have access to add or edit rooms.";

    private async Task<Room> LoadTypeOfAsync(Guid unitId, CancellationToken ct) =>
        await db.Rooms.Include(r => r.Units).FirstOrDefaultAsync(r => r.Units.Any(u => u.Id == unitId), ct) ?? throw new NotFoundException("Room");

    internal static IEnumerable<string> SplitLines(string? text) =>
        (text ?? "").Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public class RoomInput
{
    public Guid? Id { get; set; }
    public Guid RoomTypeId { get; set; }
    public Guid? BranchId { get; set; }
    public string RoomNumber { get; set; } = "";
    public string? Phone { get; set; }
    public string? Floor { get; set; }
    public decimal RatePerNight { get; set; }
    public int MaxAdults { get; set; } = 2;
    public int MaxChildren { get; set; } = 1;
    public string? Tagline { get; set; }
    public string? Description { get; set; }
    public string? BedInfo { get; set; }
    public string? Size { get; set; }
    /// <summary>One amenity per line.</summary>
    public string? Amenities { get; set; }
    public List<string> Images { get; set; } = [];
    public bool IsActive { get; set; } = true;
    public bool IsFeatured { get; set; }
}
