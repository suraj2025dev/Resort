using GodValley.Domain.Common;

namespace GodValley.Domain.Restaurant;

/// <summary>A food order for a restaurant table (dine-in) or for a guest room (room service).</summary>
public class FoodOrder : AggregateRoot, IBranchOwned
{
    private readonly List<FoodOrderItem> _items = [];

    public string Code { get; private set; } = "";
    public FoodOrderType Type { get; private set; }
    public Guid? TableId { get; private set; }
    public string? TableTitle { get; private set; }
    public Guid? BookingId { get; private set; }
    public string? BookingCode { get; private set; }
    public string? RoomNumber { get; private set; }
    /// <summary>Name of the branch the table or room is in, so tickets reach the right kitchen.</summary>
    public Guid? BranchId { get; private set; }
    public string? BranchName { get; private set; }
    /// <summary>The registered customer the order is billed to, if any.</summary>
    public string? CustomerUserId { get; private set; }
    public string? CustomerCode { get; private set; }
    public string? CustomerName { get; private set; }
    public string? CustomerPhone { get; private set; }
    public string? Note { get; private set; }
    public FoodOrderStatus Status { get; private set; } = FoodOrderStatus.Open;
    public string? CancellationReason { get; private set; }
    public string? CancellationRemarks { get; private set; }
    /// <summary>The invoice that settled it. An open order keeps a voided one, which tells it apart from the order of the guests at the table now.</summary>
    public Guid? InvoiceId { get; private set; }
    /// <summary>Who took the order.</summary>
    public string? PlacedByUserId { get; private set; }
    public string? PlacedByName { get; private set; }
    public IReadOnlyCollection<FoodOrderItem> Items => _items;

    public decimal Total => _items.Where(i => i.Status != FoodItemStatus.Cancelled).Sum(i => i.LineTotal);
    public bool IsOpen => Status == FoodOrderStatus.Open;

    /// <summary>What staff see: Cooking, Served, Charged to room, Paid or Cancelled.</summary>
    public string Stage => StageOf(Status, _items.Select(i => i.Status));

    public static string StageOf(FoodOrderStatus status, IEnumerable<FoodItemStatus> items) => status switch
    {
        FoodOrderStatus.Cancelled => "Cancelled",
        FoodOrderStatus.Paid => "Paid",
        FoodOrderStatus.ChargedToRoom => "Charged to room",
        _ => items.Any(i => i == FoodItemStatus.Cooking) ? "Cooking"
            : items.Any(i => i == FoodItemStatus.Served) ? "Served" : "Open",
    };

    private FoodOrder() { }

    public static FoodOrder ForTable(string code, DiningTable table, string? customerName, string? customerPhone, string? note,
        Actor placedBy) =>
        new()
        {
            Code = Guard.NotEmpty(code, "Code", 30),
            Type = FoodOrderType.DineIn,
            TableId = table.Id,
            TableTitle = table.Title,
            CustomerName = Guard.Optional(customerName, "Customer", 200),
            CustomerPhone = Guard.Optional(customerPhone, "Contact", 30),
            Note = Guard.Optional(note, "Note", 1000),
            PlacedByUserId = placedBy.UserId,
            PlacedByName = placedBy.Name,
        };

    public static FoodOrder ForRoom(string code, Guid bookingId, string bookingCode, string roomNumber, string guestName, string? phone, string? note,
        Actor placedBy) =>
        new()
        {
            Code = Guard.NotEmpty(code, "Code", 30),
            Type = FoodOrderType.RoomService,
            BookingId = bookingId,
            BookingCode = bookingCode,
            RoomNumber = Guard.NotEmpty(roomNumber, "Room number", 20),
            CustomerName = guestName,
            CustomerPhone = phone,
            Note = Guard.Optional(note, "Note", 1000),
            PlacedByUserId = placedBy.UserId,
            PlacedByName = placedBy.Name,
        };

    public void SetBranch(Guid? branchId, string? branchName)
    {
        BranchId = branchId;
        BranchName = Guard.Optional(branchName, "Branch", 100);
    }

    public void AddItem(Dish dish, int quantity, string? remarks, PrepStation station, Actor addedBy)
    {
        EnsureOpen();
        if (!dish.IsAvailable) throw new DomainException($"{dish.Title} is not available right now.");
        Guard.Positive(quantity, "Quantity");
        // Merge only into a line the kitchen hasn't had a ticket for yet, so every ticket shows exactly what to prepare.
        var pending = _items.FirstOrDefault(i => i.DishId == dish.Id && i.Status == FoodItemStatus.Cooking && i.Remarks == remarks && i.TicketCode is null);
        if (pending is not null) pending.Increase(quantity);
        else _items.Add(new FoodOrderItem(Id, dish.Id, dish.Title, dish.Rate, quantity, Guard.Optional(remarks, "Remarks", 300), station, addedBy.Name));
    }

    /// <summary>Marks a dish as served and records who served it. The kitchen or bar must have its ticket first.</summary>
    public void ServeItem(Guid itemId, Actor servedBy, DateTime nowUtc)
    {
        EnsureOpen();
        Item(itemId).Serve(servedBy, nowUtc);
    }

    /// <summary>Marks every dish still cooking (optionally only one ticket's) as served.</summary>
    public void ServeAll(Actor servedBy, DateTime nowUtc, string? ticketCode = null)
    {
        EnsureOpen();
        foreach (var i in _items.Where(i => i.Status == FoodItemStatus.Cooking && (ticketCode is null || i.TicketCode == ticketCode)))
            i.Serve(servedBy, nowUtc);
    }

    /// <summary>Supervisor correction: puts a served dish back to cooking.</summary>
    public void ReturnItemToCooking(Guid itemId)
    {
        EnsureOpen();
        Item(itemId).ReturnToCooking();
    }

    /// <summary>Supervisor correction: takes a dish off the bill.</summary>
    public void CancelItem(Guid itemId)
    {
        EnsureOpen();
        Item(itemId).SetStatus(FoodItemStatus.Cancelled);
    }

    private FoodOrderItem Item(Guid itemId) => _items.FirstOrDefault(i => i.Id == itemId) ?? throw new DomainException("Order item not found.");

    public void UpdateNote(string? note) => Note = Guard.Optional(note, "Note", 1000);

    public void SetCustomer(string? name, string? phone)
    {
        CustomerName = Guard.Optional(name, "Customer", 200);
        CustomerPhone = Guard.Optional(phone, "Contact", 30);
    }

    /// <summary>Puts the order, and so its bill, in the name of a registered customer.</summary>
    public void LinkCustomer(string userId, string code, string name, string? phone)
    {
        EnsureOpen();
        CustomerUserId = Guard.NotEmpty(userId, "Customer", 450);
        CustomerCode = Guard.NotEmpty(code, "Customer code", 30);
        SetCustomer(name, phone);
    }

    /// <summary>Undoes a wrong link. The name goes too, because it came from the account.</summary>
    public void UnlinkCustomer()
    {
        EnsureOpen();
        if (CustomerUserId is null) return;
        CustomerUserId = CustomerCode = null;
        SetCustomer(null, null);
    }

    /// <summary>
    /// Shows a past order in a customer's account, or takes it out again (null). Unlike <see cref="LinkCustomer"/> it leaves the
    /// name on the order alone, because its bill was already issued in that name.
    /// </summary>
    public void SetAccount(string? userId, string? code)
    {
        if (userId is not null && CustomerUserId is not null && CustomerUserId != userId)
            throw new DomainException("This order already belongs to another account.");
        CustomerUserId = userId;
        CustomerCode = Guard.Optional(code, "Customer code", 30);
    }

    public void EnsureHasItems()
    {
        if (!_items.Any(i => i.Status != FoodItemStatus.Cancelled)) throw new DomainException("Add at least one dish to the order.");
    }

    /// <summary>An order can only be settled once every dish went out on a ticket and was marked served.</summary>
    public void EnsureAllServed()
    {
        var waiting = _items.Where(i => i.Status == FoodItemStatus.Cooking).Select(i => i.Title).Distinct().ToList();
        if (waiting.Count > 0)
            throw new DomainException($"Order {Code} still has dishes cooking: {string.Join(", ", waiting)}. " +
                                      "Kitchen staff or a waiter must mark them served before the bill is settled.");
    }

    /// <summary>Closes the order after a restaurant invoice has been paid.</summary>
    public void MarkPaid(Guid invoiceId)
    {
        EnsureOpen();
        EnsureHasItems();
        EnsureAllServed();
        InvoiceId = invoiceId;
        Status = FoodOrderStatus.Paid;
        CompleteItems();
    }

    /// <summary>Closes a room-service order by charging it to the guest's room bill.</summary>
    public void ChargeToRoom()
    {
        EnsureOpen();
        if (Type != FoodOrderType.RoomService) throw new DomainException("Only room service orders can be charged to a room.");
        EnsureHasItems();
        EnsureAllServed();
        Status = FoodOrderStatus.ChargedToRoom;
        CompleteItems();
    }

    public void MarkSettledWithRoomBill(Guid invoiceId)
    {
        if (Status is FoodOrderStatus.Cancelled) return;
        InvoiceId = invoiceId;
        Status = FoodOrderStatus.Paid;
        CompleteItems();
    }

    /// <summary>Opens a paid order again, with its dishes served, because its invoice is voided. It can then be corrected and billed again, or cancelled.</summary>
    public void Reopen()
    {
        if (Status != FoodOrderStatus.Paid) throw new DomainException($"Order {Code} is not paid.");
        Status = FoodOrderStatus.Open;
        foreach (var i in _items) i.Reopen();
    }

    /// <summary>Puts a settled room-service order back on the room, because the final bill it was on is voided.</summary>
    public void ReopenOnRoomBill()
    {
        if (Status != FoodOrderStatus.Paid || BookingId is null) throw new DomainException($"Order {Code} was not settled with a room bill.");
        InvoiceId = null;
        Status = FoodOrderStatus.ChargedToRoom;
    }

    /// <summary>Items for a station that are not on any ticket yet.</summary>
    public IReadOnlyList<FoodOrderItem> UnticketedItems(PrepStation station) =>
        _items.Where(i => i.Station == station && i.TicketCode is null && i.Status == FoodItemStatus.Cooking).ToList();

    /// <summary>Puts every new item for the station on a ticket (KOT or BOT) and returns them.</summary>
    public IReadOnlyList<FoodOrderItem> IssueTicket(PrepStation station, string ticketCode, DateTime nowUtc)
    {
        EnsureOpen();
        var items = UnticketedItems(station);
        if (items.Count == 0) throw new DomainException($"There are no new {(station == PrepStation.Bar ? "bar" : "kitchen")} items to send.");
        foreach (var i in items) i.SetTicket(ticketCode, nowUtc);
        return items;
    }

    /// <summary>Once the order is closed (paid or charged to the room) no dish is left cooking or waiting.</summary>
    private void CompleteItems()
    {
        foreach (var i in _items.Where(i => i.Status is FoodItemStatus.Cooking or FoodItemStatus.Served)) i.SetStatus(FoodItemStatus.Completed);
    }

    public void Cancel(string reason, string? remarks)
    {
        EnsureOpen();
        CancellationReason = Guard.NotEmpty(reason, "Reason", 200);
        CancellationRemarks = Guard.Optional(remarks, "Remarks", 1000);
        Status = FoodOrderStatus.Cancelled;
    }

    private void EnsureOpen()
    {
        if (Status != FoodOrderStatus.Open) throw new DomainException($"This order is {Status} and cannot be changed.");
    }
}

public class FoodOrderItem : Entity
{
    public Guid FoodOrderId { get; private set; }
    public Guid DishId { get; private set; }
    public string Title { get; private set; } = "";
    public decimal Rate { get; private set; }
    public int Quantity { get; private set; }
    public string? Remarks { get; private set; }
    public PrepStation Station { get; private set; }
    /// <summary>The KOT or BOT number this item was sent on; null until sent.</summary>
    public string? TicketCode { get; private set; }
    public DateTime? TicketedAtUtc { get; private set; }
    public string? AddedByName { get; private set; }
    public string? ServedByUserId { get; private set; }
    public string? ServedByName { get; private set; }
    public DateTime? ServedAtUtc { get; private set; }
    public FoodItemStatus Status { get; private set; } = FoodItemStatus.Cooking;
    public decimal LineTotal => Rate * Quantity;

    private FoodOrderItem() { }

    internal FoodOrderItem(Guid orderId, Guid dishId, string title, decimal rate, int quantity, string? remarks, PrepStation station,
        string addedByName)
    {
        Station = station;
        AddedByName = addedByName;
        FoodOrderId = orderId;
        DishId = dishId;
        Title = title;
        Rate = rate;
        Quantity = quantity;
        Remarks = remarks;
    }

    internal void Increase(int quantity) => Quantity += quantity;

    internal void SetTicket(string code, DateTime nowUtc)
    {
        TicketCode = code;
        TicketedAtUtc = nowUtc;
    }

    internal void Serve(Actor by, DateTime nowUtc)
    {
        if (Status == FoodItemStatus.Served) throw new DomainException($"{Title} was already marked served by {ServedByName ?? "someone else"}.");
        if (TicketCode is null) throw new DomainException($"{Title} has not been sent to the {(Station == PrepStation.Bar ? "bar" : "kitchen")} yet.");
        SetStatus(FoodItemStatus.Served);
        ServedByUserId = by.UserId;
        ServedByName = by.Name;
        ServedAtUtc = nowUtc;
    }

    internal void ReturnToCooking()
    {
        if (Status != FoodItemStatus.Served) throw new DomainException("Only a served item can go back to cooking.");
        SetStatus(FoodItemStatus.Cooking);
        ServedByUserId = null;
        ServedByName = null;
        ServedAtUtc = null;
    }

    internal void Reopen()
    {
        if (Status == FoodItemStatus.Completed) Status = FoodItemStatus.Served;
    }

    internal void SetStatus(FoodItemStatus status)
    {
        if (Status == FoodItemStatus.Cancelled) throw new DomainException("A cancelled item cannot be changed.");
        if (Status == FoodItemStatus.Completed) throw new DomainException("A completed item cannot be changed.");
        Status = status;
    }
}

public enum FoodOrderType { DineIn = 0, RoomService = 1 }

public enum FoodOrderStatus { Open = 0, ChargedToRoom = 1, Paid = 2, Cancelled = 3 }

/// <summary>Cooking (sent to kitchen or bar), Served (at the table or room), Completed (order paid or charged), Cancelled.</summary>
public enum FoodItemStatus { Cooking = 0, Served = 1, Cancelled = 2, Completed = 3 }
