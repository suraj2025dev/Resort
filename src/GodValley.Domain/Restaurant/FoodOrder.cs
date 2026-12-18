using GodValley.Domain.Common;

namespace GodValley.Domain.Restaurant;

/// <summary>A food order for a restaurant table (dine-in) or for a guest room (room service).</summary>
public class FoodOrder : AggregateRoot
{
    private readonly List<FoodOrderItem> _items = [];

    public string Code { get; private set; } = "";
    public FoodOrderType Type { get; private set; }
    public Guid? TableId { get; private set; }
    public string? TableTitle { get; private set; }
    public Guid? BookingId { get; private set; }
    public string? BookingCode { get; private set; }
    public string? RoomNumber { get; private set; }
    public string? CustomerName { get; private set; }
    public string? CustomerPhone { get; private set; }
    public string? Note { get; private set; }
    public FoodOrderStatus Status { get; private set; } = FoodOrderStatus.Open;
    public string? CancellationReason { get; private set; }
    public string? CancellationRemarks { get; private set; }
    public Guid? InvoiceId { get; private set; }
    public IReadOnlyCollection<FoodOrderItem> Items => _items;

    public decimal Total => _items.Where(i => i.Status != FoodItemStatus.Cancelled).Sum(i => i.LineTotal);
    public bool IsOpen => Status == FoodOrderStatus.Open;

    private FoodOrder() { }

    public static FoodOrder ForTable(string code, DiningTable table, string? customerName, string? customerPhone, string? note) =>
        new()
        {
            Code = Guard.NotEmpty(code, "Code", 30),
            Type = FoodOrderType.DineIn,
            TableId = table.Id,
            TableTitle = table.Title,
            CustomerName = Guard.Optional(customerName, "Customer", 200),
            CustomerPhone = Guard.Optional(customerPhone, "Contact", 30),
            Note = Guard.Optional(note, "Note", 1000),
        };

    public static FoodOrder ForRoom(string code, Guid bookingId, string bookingCode, string roomNumber, string guestName, string? phone, string? note) =>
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
        };

    public void AddItem(Dish dish, int quantity, string? remarks = null)
    {
        EnsureOpen();
        if (!dish.IsAvailable) throw new DomainException($"{dish.Title} is not available right now.");
        Guard.Positive(quantity, "Quantity");
        var pending = _items.FirstOrDefault(i => i.DishId == dish.Id && i.Status == FoodItemStatus.Processing && i.Remarks == remarks);
        if (pending is not null) pending.Increase(quantity);
        else _items.Add(new FoodOrderItem(Id, dish.Id, dish.Title, dish.Rate, quantity, Guard.Optional(remarks, "Remarks", 300)));
    }

    public void SetItemStatus(Guid itemId, FoodItemStatus status)
    {
        EnsureOpen();
        var item = _items.FirstOrDefault(i => i.Id == itemId) ?? throw new DomainException("Order item not found.");
        item.SetStatus(status);
    }

    public void UpdateNote(string? note) => Note = Guard.Optional(note, "Note", 1000);

    public void SetCustomer(string? name, string? phone)
    {
        CustomerName = Guard.Optional(name, "Customer", 200);
        CustomerPhone = Guard.Optional(phone, "Contact", 30);
    }

    public void EnsureHasItems()
    {
        if (!_items.Any(i => i.Status != FoodItemStatus.Cancelled)) throw new DomainException("Add at least one dish to the order.");
    }

    /// <summary>Closes the order after a restaurant invoice has been paid.</summary>
    public void MarkPaid(Guid invoiceId)
    {
        EnsureOpen();
        EnsureHasItems();
        InvoiceId = invoiceId;
        Status = FoodOrderStatus.Paid;
    }

    /// <summary>Closes a room-service order by charging it to the guest's room bill.</summary>
    public void ChargeToRoom()
    {
        EnsureOpen();
        if (Type != FoodOrderType.RoomService) throw new DomainException("Only room service orders can be charged to a room.");
        EnsureHasItems();
        Status = FoodOrderStatus.ChargedToRoom;
    }

    public void MarkSettledWithRoomBill(Guid invoiceId)
    {
        if (Status is FoodOrderStatus.Cancelled) return;
        InvoiceId = invoiceId;
        Status = FoodOrderStatus.Paid;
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
    public FoodItemStatus Status { get; private set; } = FoodItemStatus.Processing;
    public decimal LineTotal => Rate * Quantity;

    private FoodOrderItem() { }

    internal FoodOrderItem(Guid orderId, Guid dishId, string title, decimal rate, int quantity, string? remarks)
    {
        FoodOrderId = orderId;
        DishId = dishId;
        Title = title;
        Rate = rate;
        Quantity = quantity;
        Remarks = remarks;
    }

    internal void Increase(int quantity) => Quantity += quantity;

    internal void SetStatus(FoodItemStatus status)
    {
        if (Status == FoodItemStatus.Cancelled) throw new DomainException("A cancelled item cannot be changed.");
        Status = status;
    }
}

public enum FoodOrderType { DineIn = 0, RoomService = 1 }

public enum FoodOrderStatus { Open = 0, ChargedToRoom = 1, Paid = 2, Cancelled = 3 }

public enum FoodItemStatus { Processing = 0, Served = 1, Cancelled = 2 }
