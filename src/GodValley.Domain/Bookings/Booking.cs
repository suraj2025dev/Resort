using GodValley.Domain.Common;
using GodValley.Domain.Packages;
using GodValley.Domain.Rooms;

namespace GodValley.Domain.Bookings;

/// <summary>
/// A resort reservation: one stay period, one or more rooms, an optional package and optional extra services.
/// Pricing is snapshotted when the booking is made so later rate changes do not affect it.
/// </summary>
public class Booking : AggregateRoot, IBranchOwned
{
    private readonly List<BookingRoom> _rooms = [];
    private readonly List<BookingServiceLine> _services = [];
    private readonly List<BookingPackageItem> _packageItems = [];
    private readonly List<BookingPayment> _payments = [];

    public string Code { get; private set; } = "";
    public BookingSource Source { get; private set; }
    public string? CustomerUserId { get; private set; }
    /// <summary>Code of the registered customer this is for, for example GVC000012.</summary>
    public string? CustomerCode { get; private set; }
    public ContactDetails Guest { get; private set; } = null!;
    public StayPeriod Stay { get; private set; } = null!;
    public string? SpecialRequest { get; private set; }
    /// <summary>The branch and its name when it was booked. Empty while the resort has no branches.</summary>
    public Guid? BranchId { get; private set; }
    public string? BranchName { get; private set; }

    /// <summary>The catalogue package this started from. Null when the package was made up for this guest.</summary>
    public Guid? PackageId { get; private set; }
    public string? PackageTitle { get; private set; }
    public decimal PackageRatePerPerson { get; private set; }
    public int PackageGuests { get; private set; }

    public BookingStatus Status { get; private set; } = BookingStatus.Pending;
    /// <summary>When the rooms of a booking made on the website are released if staff have not confirmed it. Null for bookings made by staff.</summary>
    public DateTime? HoldUntilUtc { get; private set; }
    /// <summary>Whether the rooms are only held for now: nobody has confirmed the booking or taken a payment for it.</summary>
    public bool IsOnHold => HoldUntilUtc is not null && Status == BookingStatus.Pending && AmountPaid <= 0;
    public PaymentStatus PaymentStatus { get; private set; } = PaymentStatus.Unpaid;
    public PaymentMethod PaymentMethod { get; private set; } = PaymentMethod.PayAtResort;
    public decimal AmountPaid { get; private set; }
    public decimal ServiceChargeRate { get; private set; }
    public decimal VatRate { get; private set; }

    public string? CancellationReason { get; private set; }
    public string? CancellationRemarks { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public DateTime? CheckedInAtUtc { get; private set; }
    /// <summary>Adults who actually arrived and stayed, recorded at check-in.</summary>
    public int? ArrivedAdults { get; private set; }
    /// <summary>Children who actually arrived and stayed, recorded at check-in.</summary>
    public int? ArrivedChildren { get; private set; }
    public DateTime? CheckedOutAtUtc { get; private set; }
    public string? InternalNote { get; private set; }

    public IReadOnlyCollection<BookingRoom> Rooms => _rooms;
    public IReadOnlyCollection<BookingServiceLine> Services => _services;
    /// <summary>What the package holds for this guest. A copy, so it can differ from the catalogue package.</summary>
    public IReadOnlyCollection<BookingPackageItem> PackageItems => _packageItems;
    /// <summary>
    /// Every payment taken before the final bill, with its date. Bookings from before this was kept can have paid more than these add up to.
    /// </summary>
    public IReadOnlyCollection<BookingPayment> Payments => _payments;
    public bool HasPackage => PackageTitle is not null;

    public int Nights => Stay.Nights;
    public int TotalAdults => _rooms.Sum(r => r.Adults);
    public int TotalChildren => _rooms.Sum(r => r.Children);
    public int TotalGuests => TotalAdults + TotalChildren;
    /// <summary>The physical rooms assigned to this booking.</summary>
    public IReadOnlyList<Guid> RoomUnitIds => _rooms.SelectMany(r => r.Units).Select(u => u.RoomUnitId).ToList();
    public int TotalRoomCount => _rooms.Sum(r => r.Quantity);
    public decimal RoomsTotal => _rooms.Sum(r => r.LineTotal(Nights));
    public decimal PackageTotal => PackageRatePerPerson * PackageGuests + _packageItems.Sum(i => i.LineTotal(PackageGuests, Nights));
    /// <summary>The package items in words, for example "1 x Deluxe Room, Breakfast".</summary>
    public string PackageContents => string.Join(", ", _packageItems.OrderBy(i => i.DisplayOrder).Select(i => i.Label));
    public decimal ServicesTotal => _services.Sum(s => s.LineTotal);
    public decimal Subtotal => RoomsTotal + PackageTotal + ServicesTotal;
    public PriceBreakdown Price => new TaxPolicy(ServiceChargeRate, VatRate).Calculate(Subtotal);
    public decimal GrandTotal => Price.GrandTotal;
    public decimal BalanceDue => Math.Max(0, GrandTotal - AmountPaid);
    public bool IsActive => Status is BookingStatus.Pending or BookingStatus.Confirmed or BookingStatus.CheckedIn;

    private Booking() { }

    public static Booking Create(string code, BookingSource source, ContactDetails guest, StayPeriod stay,
        TaxPolicy taxPolicy, string? customerUserId, string? specialRequest, DateOnly today)
    {
        if (stay.CheckIn < today) throw new DomainException("Check-in date cannot be in the past.");
        return new Booking
        {
            Code = Guard.NotEmpty(code, "Booking code", 30),
            Source = source,
            Guest = guest,
            Stay = stay,
            CustomerUserId = customerUserId,
            SpecialRequest = Guard.Optional(specialRequest, "Special request", 2000),
            ServiceChargeRate = taxPolicy.ServiceChargeRate,
            VatRate = taxPolicy.VatRate,
            Status = source == BookingSource.FrontDesk ? BookingStatus.Confirmed : BookingStatus.Pending,
        };
    }

    public BookingRoom AddRoom(Room room, int quantity, int adults, int children, IReadOnlyList<RoomUnit> allocatedUnits)
    {
        EnsureEditable();
        Guard.Positive(quantity, "Number of rooms");
        if (adults < 1) throw new DomainException("At least one adult is required for each room line.");
        Guard.NotNegative(children, "Children");
        if (allocatedUnits.Count != quantity)
            throw new DomainException($"Only {allocatedUnits.Count} {room.Name} room(s) are free for these dates.");
        if (allocatedUnits.Any(u => u.RoomId != room.Id))
            throw new DomainException("Allocated rooms do not belong to the selected room type.");
        // Price and occupancy belong to each room, so one booking line only holds rooms that share them.
        var like = allocatedUnits[0];
        if (allocatedUnits.Any(u => u.RatePerNight != like.RatePerNight || u.MaxAdults != like.MaxAdults || u.MaxChildren != like.MaxChildren))
            throw new DomainException("Rooms with different prices or occupancy must be booked on separate lines.");
        if (adults > like.MaxAdults * quantity || adults + children > like.MaxGuests * quantity)
            throw new DomainException($"{room.Name} holds up to {like.MaxAdults} adults and {like.MaxGuests} guests per room. " +
                                      $"Add more rooms or reduce the guests.");

        var line = new BookingRoom(Id, room.Id, room.Name, like.RatePerNight, quantity, adults, children, like.MaxAdults, like.MaxChildren);
        foreach (var unit in allocatedUnits) line.AssignUnit(unit.Id, unit.RoomNumber);
        _rooms.Add(line);
        CoverPackageRooms();
        return line;
    }

    public void SetBranch(Guid branchId, string branchName)
    {
        BranchId = branchId;
        BranchName = Guard.NotEmpty(branchName, "Branch", 100);
    }

    public void RemoveRoom(Guid bookingRoomId)
    {
        EnsureEditable();
        var line = _rooms.FirstOrDefault(r => r.Id == bookingRoomId) ?? throw new DomainException("Room line not found.");
        _rooms.Remove(line);
        CoverPackageRooms();
    }

    public void SetPackage(Package? package, int guests)
    {
        EnsureEditable();
        if (package is null)
        {
            PackageId = null; PackageTitle = null; PackageRatePerPerson = 0; PackageGuests = 0;
            _packageItems.Clear();
            CoverPackageRooms();
            RefreshPaymentStatus();
            return;
        }
        if (!package.IsActive) throw new DomainException($"{package.Title} is not available.");
        if (Stay.Nights < package.DurationNights)
            throw new DomainException($"{package.Title} is a {package.Duration} package, so the stay must be at least {package.DurationNights} night(s).");
        CustomisePackage(package.Id, package.Title, package.RatePerPerson, guests, package.Items.OrderBy(i => i.DisplayOrder)
            .Select(i => new PackageLineData(null, i.Kind, i.SourceId, i.Title, i.Quantity, i.Price, i.Unit)));
    }

    /// <summary>
    /// Changes what the package holds and costs for this guest only. The catalogue package, rooms and services keep their
    /// own prices. Allowed until the guest checks out.
    /// </summary>
    public void CustomisePackage(Guid? packageId, string title, decimal ratePerPerson, int guests, IEnumerable<PackageLineData> items)
    {
        if (!IsActive) throw new DomainException("This booking can no longer be changed.");
        PackageTitle = Guard.NotEmpty(title, "Package name", 150);
        PackageId = packageId;
        PackageRatePerPerson = Guard.NotNegative(ratePerPerson, "Package rate");
        PackageGuests = Guard.Positive(guests, "Package guests");
        PackageLine.Sync(_packageItems, items, () => new BookingPackageItem(Id));
        if (_packageItems.Count == 0 && PackageRatePerPerson == 0) throw new DomainException("Add at least one item or a price to the package.");
        CoverPackageRooms();
        RefreshPaymentStatus();
    }

    /// <summary>Rooms the package includes that are not in the booking yet, by room type.</summary>
    public IReadOnlyList<(Guid RoomTypeId, string Title, int Count)> MissingPackageRooms() =>
        _packageItems.Where(i => i.Kind == PackageItemKind.Room).GroupBy(i => i.SourceId!.Value)
            .Select(g => (g.Key, g.First().Title, g.Sum(i => i.Quantity) - _rooms.Where(r => r.RoomId == g.Key).Sum(r => r.Quantity)))
            .Where(x => x.Item3 > 0).ToList();

    /// <summary>
    /// Rooms that the package includes are paid for by the package price, so they are not charged at the room's own rate.
    /// When there are more rooms of a type than the package includes, the dearest are covered first.
    /// </summary>
    private void CoverPackageRooms()
    {
        var left = _packageItems.Where(i => i.Kind == PackageItemKind.Room).GroupBy(i => i.SourceId!.Value).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
        foreach (var room in _rooms.OrderByDescending(r => r.RatePerNight))
        {
            var covered = Math.Min(left.GetValueOrDefault(room.RoomId), room.Quantity);
            room.CoverByPackage(covered);
            if (covered > 0) left[room.RoomId] -= covered;
        }
    }

    public void AddService(AdditionalService service, int quantity)
    {
        EnsureEditable();
        if (!service.IsActive) throw new DomainException($"{service.Title} is not available.");
        Guard.Positive(quantity, "Quantity");
        var units = service.PricingUnit == ServicePricingUnit.PerGuestPerNight ? quantity * Nights : quantity;
        var existing = _services.FirstOrDefault(s => s.ServiceId == service.Id);
        if (existing is not null) _services.Remove(existing);
        _services.Add(new BookingServiceLine(Id, service.Id, service.Title, service.Rate, quantity, units));
    }

    public void EnsureHasRooms()
    {
        if (_rooms.Count == 0) throw new DomainException("Select at least one room.");
    }

    /// <summary>Keeps the rooms only until then, unless staff confirm the booking or take a payment first.</summary>
    public void HoldUntil(DateTime utc) => HoldUntilUtc = utc;

    public void SetInternalNote(string? note) => InternalNote = Guard.Optional(note, "Note", 2000);

    public void Confirm()
    {
        if (Status != BookingStatus.Pending) throw new DomainException($"Only pending bookings can be confirmed (this one is {Status}).");
        Status = BookingStatus.Confirmed;
    }

    /// <summary>Attaches a booking to a customer account: one who proved they own it, or one staff looked up.</summary>
    public void LinkToCustomer(string userId, string? customerCode = null)
    {
        if (CustomerUserId is not null && CustomerUserId != userId)
            throw new DomainException("This booking already belongs to another account.");
        CustomerUserId = Guard.NotEmpty(userId, "Customer", 450);
        CustomerCode = Guard.Optional(customerCode, "Customer code", 30);
    }

    /// <summary>Takes the booking off an account it was linked to by mistake.</summary>
    public void UnlinkCustomer() => CustomerUserId = CustomerCode = null;

    public void CheckIn(DateTime nowUtc) => CheckIn(nowUtc, TotalAdults, TotalChildren);

    /// <summary>Checks the guests in and records how many adults and children actually arrived.</summary>
    public void CheckIn(DateTime nowUtc, int adults, int children)
    {
        if (Status is not (BookingStatus.Pending or BookingStatus.Confirmed))
            throw new DomainException($"This booking cannot be checked in (it is {Status}).");
        if (adults < 1) throw new DomainException("At least one adult must check in.");
        Guard.NotNegative(children, "Children");
        ArrivedAdults = adults;
        ArrivedChildren = children;
        Status = BookingStatus.CheckedIn;
        CheckedInAtUtc = nowUtc;
    }

    public void CheckOut(DateTime nowUtc)
    {
        if (Status != BookingStatus.CheckedIn) throw new DomainException("Only checked-in bookings can be checked out.");
        if (BalanceDue > 0) throw new DomainException($"Settle the balance of NPR {BalanceDue:N2} before check-out.");
        Status = BookingStatus.CheckedOut;
        CheckedOutAtUtc = nowUtc;
    }

    public void Cancel(string reason, string? remarks, DateTime nowUtc)
    {
        if (Status is BookingStatus.Cancelled or BookingStatus.CheckedOut or BookingStatus.CheckedIn)
            throw new DomainException($"This booking cannot be cancelled (it is {Status}).");
        CancellationReason = Guard.NotEmpty(reason, "Reason", 200);
        CancellationRemarks = Guard.Optional(remarks, "Remarks", 1000);
        CancelledAtUtc = nowUtc;
        Status = BookingStatus.Cancelled;
    }

    public void RecordPayment(decimal amount, PaymentMethod method, DateTime? paidAtUtc = null)
    {
        if (amount <= 0) throw new DomainException("Payment amount must be greater than zero.");
        if (Status == BookingStatus.Cancelled) throw new DomainException("Cannot take payment for a cancelled booking.");
        AmountPaid += amount;
        _payments.Add(new BookingPayment(Id, amount, method, paidAtUtc ?? DateTime.UtcNow));
        PaymentMethod = method;
        RefreshPaymentStatus();
    }

    /// <summary>Marks the stay as fully paid after the final resort invoice is settled.</summary>
    public void MarkSettled(PaymentMethod method)
    {
        if (Status == BookingStatus.Cancelled) throw new DomainException("Cannot settle a cancelled booking.");
        AmountPaid = Math.Max(AmountPaid, GrandTotal);
        PaymentMethod = method;
        PaymentStatus = PaymentStatus.Paid;
    }

    /// <summary>Undoes <see cref="MarkSettled"/> when the final invoice is voided: only the advance counts as paid again.</summary>
    public void ReopenBill(decimal advancePaid)
    {
        AmountPaid = Guard.NotNegative(advancePaid, "Advance");
        RefreshPaymentStatus();
    }

    private void RefreshPaymentStatus() =>
        PaymentStatus = AmountPaid <= 0 ? PaymentStatus.Unpaid : AmountPaid >= GrandTotal ? PaymentStatus.Paid : PaymentStatus.Partial;

    private void EnsureEditable()
    {
        if (Status is not (BookingStatus.Pending or BookingStatus.Confirmed))
            throw new DomainException("This booking can no longer be changed.");
    }
}

/// <summary>An advance, or any other payment taken before the final bill.</summary>
public class BookingPayment : Entity
{
    public Guid BookingId { get; private set; }
    public decimal Amount { get; private set; }
    public PaymentMethod Method { get; private set; }
    public DateTime PaidAtUtc { get; private set; }

    private BookingPayment() { }

    internal BookingPayment(Guid bookingId, decimal amount, PaymentMethod method, DateTime paidAtUtc)
    {
        BookingId = bookingId;
        Amount = amount;
        Method = method;
        PaidAtUtc = paidAtUtc;
    }
}

public class BookingRoom : Entity
{
    private readonly List<BookingRoomUnit> _units = [];

    public Guid BookingId { get; private set; }
    public Guid RoomId { get; private set; }
    public string RoomName { get; private set; } = "";
    public decimal RatePerNight { get; private set; }
    public int Quantity { get; private set; }
    public int Adults { get; private set; }
    public int Children { get; private set; }
    /// <summary>How many of these rooms are included in the package and so not charged here.</summary>
    public int PackageQuantity { get; private set; }
    public int ChargedQuantity => Quantity - PackageQuantity;
    public int CapacityAdults { get; private set; }
    public int CapacityChildren { get; private set; }
    public IReadOnlyCollection<BookingRoomUnit> Units => _units;

    public decimal LineTotal(int nights) => RatePerNight * nights * ChargedQuantity;
    public string RoomNumbers => string.Join(", ", _units.Select(u => u.RoomNumber));

    private BookingRoom() { }

    internal BookingRoom(Guid bookingId, Guid roomId, string roomName, decimal rate, int quantity, int adults, int children,
        int capacityAdults, int capacityChildren)
    {
        BookingId = bookingId;
        RoomId = roomId;
        RoomName = roomName;
        RatePerNight = rate;
        Quantity = quantity;
        Adults = adults;
        Children = children;
        CapacityAdults = capacityAdults;
        CapacityChildren = capacityChildren;
    }

    internal void CoverByPackage(int quantity) => PackageQuantity = quantity;

    internal void AssignUnit(Guid roomUnitId, string roomNumber) => _units.Add(new BookingRoomUnit(Id, roomUnitId, roomNumber));
}

/// <summary>Links a booked room line to the physical room (room number) the guest will stay in.</summary>
public class BookingRoomUnit : Entity
{
    public Guid BookingRoomId { get; private set; }
    public Guid RoomUnitId { get; private set; }
    public string RoomNumber { get; private set; } = "";

    private BookingRoomUnit() { }

    internal BookingRoomUnit(Guid bookingRoomId, Guid roomUnitId, string roomNumber)
    {
        BookingRoomId = bookingRoomId;
        RoomUnitId = roomUnitId;
        RoomNumber = roomNumber;
    }
}

public class BookingServiceLine : Entity
{
    public Guid BookingId { get; private set; }
    public Guid ServiceId { get; private set; }
    public string Title { get; private set; } = "";
    public decimal Rate { get; private set; }
    public int Quantity { get; private set; }
    public int BillableUnits { get; private set; }
    public decimal LineTotal => Rate * BillableUnits;

    private BookingServiceLine() { }

    internal BookingServiceLine(Guid bookingId, Guid serviceId, string title, decimal rate, int quantity, int billableUnits)
    {
        BookingId = bookingId;
        ServiceId = serviceId;
        Title = title;
        Rate = rate;
        Quantity = quantity;
        BillableUnits = billableUnits;
    }
}

/// <summary>An item of the package as agreed with this guest.</summary>
public class BookingPackageItem : PackageLine
{
    public Guid BookingId { get; private set; }

    private BookingPackageItem() { }
    internal BookingPackageItem(Guid bookingId) => BookingId = bookingId;
}

public enum BookingSource { Online = 0, FrontDesk = 1 }

public enum BookingStatus { Pending = 0, Confirmed = 1, CheckedIn = 2, CheckedOut = 3, Cancelled = 4 }

public enum PaymentStatus { Unpaid = 0, Partial = 1, Paid = 2 }

public enum PaymentMethod { PayAtResort = 0, Cash = 1, Card = 2, ESewa = 3, Khalti = 4, BankTransfer = 5, RoomCharge = 6 }
