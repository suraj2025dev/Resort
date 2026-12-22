using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Restaurant;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Restaurant;

public sealed record OrderItemRequest(Guid DishId, int Quantity, string? Remarks = null);

public sealed record FoodOrderRowDto(Guid Id, string Code, FoodOrderType Type, DateTime CreatedAtUtc, string? CustomerName, string? Where,
    string? Note, FoodOrderStatus Status, decimal Total, IReadOnlyList<FoodOrderItemDto> Items, string? BookingCode, Guid? BookingId)
{
    /// <summary>Cooking, Served, Charged to room, Paid or Cancelled.</summary>
    public string Stage => FoodOrder.StageOf(Status, Items.Select(i => i.Status));
}

public sealed record FoodOrderItemDto(Guid Id, string Title, int Quantity, decimal Rate, decimal LineTotal, FoodItemStatus Status, string? Remarks,
    PrepStation Station = PrepStation.Kitchen, string? TicketCode = null);

/// <summary>A Kitchen Order Ticket (KOT) or Bar Order Ticket (BOT) to print for the kitchen or bar.</summary>
public sealed record OrderTicketDto(string Code, PrepStation Station, string OrderCode, FoodOrderType Type, string? Where, string? CustomerName,
    string? Note, DateTime IssuedAtUtc, IReadOnlyList<OrderTicketLine> Lines, bool Reprint)
{
    public string Title => Station == PrepStation.Bar ? "BAR ORDER TICKET (BOT)" : "KITCHEN ORDER TICKET (KOT)";
}

public sealed record OrderTicketLine(string Title, int Quantity, string? Remarks, bool Cancelled);

public class FoodOrderService(IAppDbContext db, ICodeGenerator codes, IClock clock)
{
    /// <summary>Starts an order for a table, or adds to the table's open order if there is one.</summary>
    public async Task<Guid> OrderForTableAsync(Guid tableId, string? customerName, string? phone, string? note,
        IReadOnlyList<OrderItemRequest> items, CancellationToken ct = default)
    {
        if (items.Count == 0) throw new DomainException("Add at least one dish to the order.");
        var order = await db.FoodOrders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.TableId == tableId && o.Status == FoodOrderStatus.Open, ct);
        if (order is null)
        {
            var table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId, ct) ?? throw new NotFoundException("Table");
            if (!table.IsActive) throw new DomainException($"{table.Title} is not in use.");
            order = FoodOrder.ForTable(await codes.NextAsync("GVO", 6, ct), table, customerName, phone, note);
            db.FoodOrders.Add(order);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(customerName)) order.SetCustomer(customerName, phone ?? order.CustomerPhone);
            if (!string.IsNullOrWhiteSpace(note)) order.UpdateNote(note);
        }
        await AddItemsAsync(order, items, ct);
        await db.SaveChangesAsync(ct);
        return order.Id;
    }

    /// <summary>Places a room service order for a guest who is staying at the resort.</summary>
    public async Task<Guid> OrderForRoomAsync(Guid bookingId, string roomNumber, string? note, IReadOnlyList<OrderItemRequest> items,
        CancellationToken ct = default)
    {
        if (items.Count == 0) throw new DomainException("Add at least one dish to the order.");
        var booking = await db.Bookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bookingId, ct) ?? throw new NotFoundException("Booking");
        if (booking.Status != BookingStatus.CheckedIn)
            throw new DomainException("Room service can only be ordered after the guest has checked in.");
        var assigned = await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId)
            .SelectMany(b => b.Rooms.SelectMany(r => r.Units.Select(u => u.RoomNumber))).ToListAsync(ct);
        if (!assigned.Contains(roomNumber)) throw new DomainException($"Room {roomNumber} is not part of booking {booking.Code}.");
        var order = FoodOrder.ForRoom(await codes.NextAsync("GVO", 6, ct), booking.Id, booking.Code, roomNumber, booking.Guest.FullName,
            booking.Guest.Phone, note);
        db.FoodOrders.Add(order);
        await AddItemsAsync(order, items, ct);
        await db.SaveChangesAsync(ct);
        return order.Id;
    }

    public async Task AddItemsAsync(Guid orderId, IReadOnlyList<OrderItemRequest> items, CancellationToken ct = default)
    {
        var order = await LoadAsync(orderId, ct);
        await AddItemsAsync(order, items, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task AddItemsAsync(FoodOrder order, IReadOnlyList<OrderItemRequest> items, CancellationToken ct)
    {
        var ids = items.Select(i => i.DishId).Distinct().ToList();
        var dishes = await db.Dishes.AsNoTracking().Include(d => d.Category).Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        foreach (var item in items.Where(i => i.Quantity > 0))
        {
            var dish = dishes.FirstOrDefault(d => d.Id == item.DishId) ?? throw new DomainException("A selected dish is no longer on the menu.");
            order.AddItem(dish, item.Quantity, item.Remarks, dish.Category?.Station ?? PrepStation.Kitchen);
        }
    }

    public Task SetItemStatusAsync(Guid orderId, Guid itemId, FoodItemStatus status, CancellationToken ct = default) =>
        MutateAsync(orderId, o => o.SetItemStatus(itemId, status), ct);

    /// <summary>Sends the order's new kitchen or bar items on a new KOT/BOT and returns the ticket to print.</summary>
    public async Task<OrderTicketDto> IssueTicketAsync(Guid orderId, PrepStation station, CancellationToken ct = default)
    {
        var order = await LoadAsync(orderId, ct);
        var code = await codes.NextAsync(station == PrepStation.Bar ? "BOT" : "KOT", 6, ct);
        var items = order.IssueTicket(station, code, clock.UtcNow);
        await db.SaveChangesAsync(ct);
        return ToTicket(order, code, station, items, reprint: false);
    }

    /// <summary>An earlier ticket of this order, for reprinting.</summary>
    public async Task<OrderTicketDto> GetTicketAsync(Guid orderId, string code, CancellationToken ct = default)
    {
        var order = await db.FoodOrders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new NotFoundException("Order");
        var items = order.Items.Where(i => i.TicketCode == code).ToList();
        if (items.Count == 0) throw new NotFoundException("Ticket");
        return ToTicket(order, code, items[0].Station, items, reprint: true);
    }

    private static OrderTicketDto ToTicket(FoodOrder o, string code, PrepStation station, IEnumerable<FoodOrderItem> items, bool reprint) =>
        new(code, station, o.Code, o.Type, o.Type == FoodOrderType.DineIn ? $"Table {o.TableTitle}" : $"Room {o.RoomNumber}", o.CustomerName,
            o.Note, items.Max(i => i.TicketedAtUtc) ?? DateTime.UtcNow,
            items.Select(i => new OrderTicketLine(i.Title, i.Quantity, i.Remarks, i.Status == FoodItemStatus.Cancelled)).ToList(), reprint);

    public Task ServeAllAsync(Guid orderId, CancellationToken ct = default) => MutateAsync(orderId, o => o.ServeAll(), ct);

    public Task UpdateNoteAsync(Guid orderId, string? note, CancellationToken ct = default) => MutateAsync(orderId, o => o.UpdateNote(note), ct);

    public Task SetCustomerAsync(Guid orderId, string? name, string? phone, CancellationToken ct = default) =>
        MutateAsync(orderId, o => o.SetCustomer(name, phone), ct);

    public Task CancelAsync(Guid orderId, string reason, string? remarks, CancellationToken ct = default) =>
        MutateAsync(orderId, o => o.Cancel(reason, remarks), ct);

    public Task ChargeToRoomAsync(Guid orderId, CancellationToken ct = default) => MutateAsync(orderId, o => o.ChargeToRoom(), ct);

    public async Task<FoodOrderRowDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var o = await db.FoodOrders.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct);
        return o is null ? null : ToRow(o);
    }

    public async Task<FoodOrderRowDto?> GetOpenForTableAsync(Guid tableId, CancellationToken ct = default)
    {
        var o = await db.FoodOrders.AsNoTracking().Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.TableId == tableId && x.Status == FoodOrderStatus.Open, ct);
        return o is null ? null : ToRow(o);
    }

    public async Task<PagedResult<FoodOrderRowDto>> ListAsync(FoodOrderType? type, FoodOrderStatus? status, string? search, int page,
        int pageSize, CancellationToken ct = default)
    {
        var q = db.FoodOrders.AsNoTracking();
        if (type is not null) q = q.Where(o => o.Type == type);
        if (status is not null) q = q.Where(o => o.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(o => o.Code.ToLower().Contains(s) || (o.CustomerName != null && o.CustomerName.ToLower().Contains(s))
                             || (o.TableTitle != null && o.TableTitle.ToLower().Contains(s)) || (o.RoomNumber != null && o.RoomNumber.ToLower().Contains(s)));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(o => o.CreatedAtUtc).Page(page, pageSize).Include(o => o.Items).ToListAsync(ct);
        return new PagedResult<FoodOrderRowDto>(rows.Select(ToRow).ToList(), total, page, pageSize);
    }

    /// <summary>Orders still being prepared or served, for the kitchen and floor view.</summary>
    public async Task<IReadOnlyList<FoodOrderRowDto>> ListOpenAsync(FoodOrderType? type = null, CancellationToken ct = default)
    {
        var rows = await db.FoodOrders.AsNoTracking().Where(o => o.Status == FoodOrderStatus.Open && (type == null || o.Type == type))
            .Include(o => o.Items).OrderBy(o => o.CreatedAtUtc).ToListAsync(ct);
        return rows.Select(ToRow).ToList();
    }

    public async Task<IReadOnlyList<FoodOrderRowDto>> ListForBookingAsync(Guid bookingId, CancellationToken ct = default)
    {
        var rows = await db.FoodOrders.AsNoTracking().Where(o => o.BookingId == bookingId).Include(o => o.Items)
            .OrderBy(o => o.CreatedAtUtc).ToListAsync(ct);
        return rows.Select(ToRow).ToList();
    }

    public static FoodOrderRowDto ToRow(FoodOrder o) => new(o.Id, o.Code, o.Type, o.CreatedAtUtc, o.CustomerName,
        o.Type == FoodOrderType.DineIn ? o.TableTitle : $"Room {o.RoomNumber}", o.Note, o.Status, o.Total,
        o.Items.OrderBy(i => i.Title).Select(i => new FoodOrderItemDto(i.Id, i.Title, i.Quantity, i.Rate, i.LineTotal, i.Status, i.Remarks, i.Station, i.TicketCode)).ToList(),
        o.BookingCode, o.BookingId);

    private async Task<FoodOrder> LoadAsync(Guid id, CancellationToken ct) =>
        await db.FoodOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id, ct) ?? throw new NotFoundException("Order");

    private async Task MutateAsync(Guid id, Action<FoodOrder> action, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct);
        action(order);
        await db.SaveChangesAsync(ct);
    }
}
