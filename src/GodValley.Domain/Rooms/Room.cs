using GodValley.Domain.Common;

namespace GodValley.Domain.Rooms;

/// <summary>
/// A room type such as "Deluxe Room": only a heading and a code, kept as a setting. Everything a guest sees
/// (rate, occupancy, description, amenities, photos) is entered on each physical room (<see cref="RoomUnit"/>).
/// Called "Room type" everywhere in the UI.
/// </summary>
public class Room : AggregateRoot
{
    private readonly List<RoomUnit> _units = [];

    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";

    public IReadOnlyCollection<RoomUnit> Units => _units;

    private Room() { }

    public Room(string code, string name) => Update(code, name);

    public void Update(string code, string name)
    {
        Code = Guard.NotEmpty(code, "Code", 20).ToUpperInvariant();
        Name = Guard.NotEmpty(name, "Room type name", 150);
    }

    public RoomUnit AddUnit(string roomNumber, string? phoneExtension, string? floor, RoomDetails details)
    {
        var unit = new RoomUnit(Id);
        unit.Update(roomNumber, phoneExtension, floor, details);
        EnsureNumberIsFree(unit);
        _units.Add(unit);
        return unit;
    }

    public void UpdateUnit(Guid unitId, string roomNumber, string? phoneExtension, string? floor, RoomDetails details)
    {
        var unit = Unit(unitId);
        unit.Update(roomNumber, phoneExtension, floor, details);
        EnsureNumberIsFree(unit);
    }

    /// <summary>Changes the type of a physical room, keeping its number, details and bookings.</summary>
    public void MoveUnitTo(Guid unitId, Room target)
    {
        var unit = Unit(unitId);
        _units.Remove(unit);
        unit.SetRoomType(target.Id);
        target._units.Add(unit);
    }

    public void SetUnitStatus(Guid unitId, RoomUnitStatus status) => Unit(unitId).SetStatus(status);

    public void RemoveUnit(Guid unitId) => _units.Remove(Unit(unitId));

    /// <summary>Puts the rooms that have no branch yet into the given one.</summary>
    public void PlaceUnassignedUnits(Guid branchId)
    {
        foreach (var unit in _units.Where(u => u.BranchId is null).ToList())
        {
            unit.SetBranch(branchId);
            EnsureNumberIsFree(unit);
        }
    }

    private RoomUnit Unit(Guid unitId) => _units.FirstOrDefault(u => u.Id == unitId) ?? throw new DomainException("Room not found.");

    private void EnsureNumberIsFree(RoomUnit unit)
    {
        if (_units.Any(u => u.Id != unit.Id && u.BranchId == unit.BranchId && u.RoomNumber == unit.RoomNumber))
            throw new DomainException($"Room number {unit.RoomNumber} already exists for this room type.");
    }
}

/// <summary>What is entered when a room is created: price, occupancy, texts, amenities and photos.</summary>
public sealed record RoomDetails(decimal RatePerNight, int MaxAdults, int MaxChildren)
{
    /// <summary>The branch the room is in. Empty only while the resort has no branches.</summary>
    public Guid? BranchId { get; init; }
    public string? Tagline { get; init; }
    public string? Description { get; init; }
    public string? BedInfo { get; init; }
    public string? Size { get; init; }
    public IEnumerable<string> Amenities { get; init; } = [];
    public IEnumerable<string> Images { get; init; } = [];
    public bool IsActive { get; init; } = true;
    public bool IsFeatured { get; init; }
}

/// <summary>A physical room with its own number (for example A545), price, occupancy, description, amenities and photos.</summary>
public class RoomUnit : Entity, IBranchOwned
{
    /// <summary>The room type.</summary>
    public Guid RoomId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string RoomNumber { get; private set; } = "";
    public string? PhoneExtension { get; private set; }
    public string? Floor { get; private set; }
    public RoomUnitStatus Status { get; private set; } = RoomUnitStatus.InService;

    public decimal RatePerNight { get; private set; }
    public int MaxAdults { get; private set; }
    public int MaxChildren { get; private set; }
    public string? Tagline { get; private set; }
    public string? Description { get; private set; }
    public string? BedInfo { get; private set; }
    public string? Size { get; private set; }
    public List<string> Amenities { get; private set; } = [];
    public List<string> Images { get; private set; } = [];
    /// <summary>Offered for booking, on the website and at the front desk.</summary>
    public bool IsActive { get; private set; } = true;
    public bool IsFeatured { get; private set; }

    public int MaxGuests => MaxAdults + MaxChildren;
    /// <summary>Clean or being cleaned, so it can be booked (unlike a room under maintenance).</summary>
    public bool IsUsable => Status is RoomUnitStatus.InService or RoomUnitStatus.Cleaning;

    private RoomUnit() { }

    internal RoomUnit(Guid roomId) => RoomId = roomId;

    internal void Update(string roomNumber, string? phoneExtension, string? floor, RoomDetails d)
    {
        RoomNumber = Guard.NotEmpty(roomNumber, "Room number", 20).ToUpperInvariant();
        PhoneExtension = Guard.Optional(phoneExtension, "Phone", 20);
        Floor = Guard.Optional(floor, "Floor", 20);
        BranchId = d.BranchId;
        if (d.RatePerNight <= 0) throw new DomainException("Room rate must be greater than zero.");
        RatePerNight = d.RatePerNight;
        MaxAdults = Guard.Positive(d.MaxAdults, "Adults capacity");
        MaxChildren = Guard.NotNegative(d.MaxChildren, "Children capacity");
        Tagline = Guard.Optional(d.Tagline, "Tagline", 200);
        Description = Guard.Optional(d.Description, "Description", 4000);
        BedInfo = Guard.Optional(d.BedInfo, "Bed info", 100);
        Size = Guard.Optional(d.Size, "Size", 50);
        Amenities = d.Amenities.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct().Take(40).ToList();
        Images = d.Images.Where(i => !string.IsNullOrWhiteSpace(i)).Take(10).ToList();
        IsActive = d.IsActive;
        IsFeatured = d.IsFeatured;
    }

    internal void SetBranch(Guid branchId) => BranchId = branchId;

    internal void SetRoomType(Guid roomId) => RoomId = roomId;

    internal void SetStatus(RoomUnitStatus status) => Status = status;
}

public enum RoomUnitStatus
{
    /// <summary>Clean and ready for guests.</summary>
    InService = 0,
    Maintenance = 1,
    OutOfOrder = 2,
    /// <summary>Guest has checked out; housekeeping must clean it before it is ready again.</summary>
    Cleaning = 3,
}
