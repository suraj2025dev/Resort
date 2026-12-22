using GodValley.Domain.Common;

namespace GodValley.Domain.Rooms;

/// <summary>
/// A room type shown on the website and booked by guests (for example "Deluxe Room"): it holds the
/// occupancy, rate, description, amenities and photos. Each type has one or more physical rooms
/// (<see cref="RoomUnit"/>) with their own room numbers. Called "Room type" everywhere in the UI.
/// </summary>
public class Room : AggregateRoot
{
    private readonly List<RoomUnit> _units = [];

    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string? Tagline { get; private set; }
    public string? Description { get; private set; }
    public decimal RatePerNight { get; private set; }
    public int MaxAdults { get; private set; }
    public int MaxChildren { get; private set; }
    public string? BedInfo { get; private set; }
    public string? Size { get; private set; }
    public List<string> Amenities { get; private set; } = [];
    public List<string> Images { get; private set; } = [];
    public bool IsActive { get; private set; } = true;
    public bool IsFeatured { get; private set; }

    public IReadOnlyCollection<RoomUnit> Units => _units;
    public int MaxGuests => MaxAdults + MaxChildren;
    public string? CoverImage => Images.FirstOrDefault();

    private Room() { }

    public Room(string code, string name, decimal ratePerNight, int maxAdults, int maxChildren)
    {
        Code = Guard.NotEmpty(code, "Code", 20).ToUpperInvariant();
        UpdateDetails(name, ratePerNight, maxAdults, maxChildren, null, null, null, null);
    }

    public void UpdateDetails(string name, decimal ratePerNight, int maxAdults, int maxChildren,
        string? tagline, string? description, string? bedInfo, string? size)
    {
        Name = Guard.NotEmpty(name, "Room type name", 150);
        if (ratePerNight <= 0) throw new DomainException("Room rate must be greater than zero.");
        RatePerNight = ratePerNight;
        MaxAdults = Guard.Positive(maxAdults, "Adults capacity");
        MaxChildren = Guard.NotNegative(maxChildren, "Children capacity");
        Tagline = Guard.Optional(tagline, "Tagline", 200);
        Description = Guard.Optional(description, "Description", 4000);
        BedInfo = Guard.Optional(bedInfo, "Bed info", 100);
        Size = Guard.Optional(size, "Size", 50);
    }

    public void SetAmenities(IEnumerable<string> amenities) =>
        Amenities = amenities.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct().Take(40).ToList();

    public void SetImages(IEnumerable<string> images) => Images = images.Where(i => !string.IsNullOrWhiteSpace(i)).Take(10).ToList();

    public void SetVisibility(bool isActive, bool isFeatured)
    {
        IsActive = isActive;
        IsFeatured = isFeatured;
    }

    public RoomUnit AddUnit(string roomNumber, string? phoneExtension, string? floor = null)
    {
        roomNumber = Guard.NotEmpty(roomNumber, "Room number", 20).ToUpperInvariant();
        if (_units.Any(u => u.RoomNumber == roomNumber))
            throw new DomainException($"Room number {roomNumber} already exists for this room.");
        var unit = new RoomUnit(Id, roomNumber, phoneExtension, floor);
        _units.Add(unit);
        return unit;
    }

    public void SetUnitStatus(Guid unitId, RoomUnitStatus status)
    {
        var unit = _units.FirstOrDefault(u => u.Id == unitId) ?? throw new DomainException("Room unit not found.");
        unit.SetStatus(status);
    }

    public void RemoveUnit(Guid unitId)
    {
        var unit = _units.FirstOrDefault(u => u.Id == unitId) ?? throw new DomainException("Room unit not found.");
        _units.Remove(unit);
    }

    public bool Fits(int adults, int children) => adults <= MaxAdults && adults + children <= MaxGuests;
}

/// <summary>A physical room with its own number, for example A545.</summary>
public class RoomUnit : Entity
{
    public Guid RoomId { get; private set; }
    public string RoomNumber { get; private set; } = "";
    public string? PhoneExtension { get; private set; }
    public string? Floor { get; private set; }
    public RoomUnitStatus Status { get; private set; } = RoomUnitStatus.InService;

    private RoomUnit() { }

    internal RoomUnit(Guid roomId, string roomNumber, string? phoneExtension, string? floor)
    {
        RoomId = roomId;
        RoomNumber = roomNumber;
        PhoneExtension = Guard.Optional(phoneExtension, "Phone", 20);
        Floor = Guard.Optional(floor, "Floor", 20);
    }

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
