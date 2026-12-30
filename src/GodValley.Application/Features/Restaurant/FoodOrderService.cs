using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Billing;
using GodValley.Application.Features.Customers;
using GodValley.Application.Features.Notifications;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Notifications;
using GodValley.Domain.Restaurant;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Restaurant;

public sealed record OrderItemRequest(Guid DishId, int Quantity, string? Remarks = null);

public sealed record FoodOrderRowDto(Guid Id, string Code, FoodOrderType Type, DateTime CreatedAtUtc, string? CustomerName, string? Where,
    string? Note, FoodOrderStatus Status, decimal Total, IReadOnlyList<FoodOrderItemDto> Items, string? BookingCode, Guid? BookingId,
    string? PlacedBy)
{
    /// <summary>The registered customer the order is billed to, if any.</summary>
    public string? CustomerUserId { get; init; }
    public string? CustomerCode { get; init; }

    /// <summary>Cooking, Served, Charged to room, Paid or Cancelled.</summary>
    public string Stage => FoodOrder.StageOf(Status, Items.Select(i => i.Status));
}

public sealed record FoodOrderItemDto(Guid Id, string Title, int Quantity, decimal Rate, decimal LineTotal, FoodItemStatus Status, string? Remarks,
    PrepStation Station, string? TicketCode, DateTime? TicketedAtUtc, string? AddedBy, string? ServedBy, DateTime? ServedAtUtc);

/// <summary>A Kitchen Order Ticket (KOT) or Bar Order Ticket (BOT) to print for the kitchen or bar.</summary>
public sealed record OrderTicketDto(string Code, PrepStation Station, string OrderCode, FoodOrderType Type, string? Where, string? CustomerName,
    string? Note, DateTime IssuedAtUtc, IReadOnlyList<OrderTicketLine> Lines, bool Reprint)
{
    public string Title => Station == PrepStation.Bar ? "BAR ORDER TICKET (BOT)" : "KITCHEN ORDER TICKET (KOT)";
}

public sealed record OrderTicketLine(string Title, int Quantity, string? Remarks, bool Cancelled);

public class FoodOrderService(IAppDbContext db, ICodeGenerator codes, IClock clock, ICurrentUser user, NotificationService notifications,
    ICustomerDirectory customers)
{
    private const string DeniedOrder = "You don't have access to take orders.";
    private const string DeniedServe = "Only kitchen staff and waiters can mark dishes served.";
    private const string DeniedOverride = "The kitchen or bar already has this order. Only an administrator or manager can change its cooking or served status.";

    /// <summary>
    /// Starts an order for a table, or adds to the table's open order if there is one. With a registered customer the order and
    /// its bill are in the name of their account.
    /// </summary>
    public async Task<Guid> OrderForTableAsync(Guid tableId, string? customerName, string? phone, string? note,
        IReadOnlyList<OrderItemRequest> items, string? customerUserId = null, CancellationToken ct = default)
    {
        user.Demand(DeniedOrder, Permissions.OrdersCreate);
        if (items.Count == 0) throw new DomainException("Add at least one dish to the order.");
        var customer = customerUserId is null ? null : await customers.GetAsync(customerUserId, ct) ?? throw new NotFoundException("Customer");
        var order = await db.FoodOrders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.TableId == tableId && o.Status == FoodOrderStatus.Open && o.InvoiceId == null, ct);
        if (order is null)
        {
            var table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId, ct) ?? throw new NotFoundException("Table");
            if (!table.IsActive) throw new DomainException($"{table.Title} is not in use.");
            order = FoodOrder.ForTable(await codes.NextAsync("GVO", 6, ct), table, customerName, phone, note, user.ToActor());
            order.SetBranch(table.BranchId, await db.Branches.Where(b => b.Id == table.BranchId).Select(b => b.Title).FirstOrDefaultAsync(ct));
            db.FoodOrders.Add(order);
        }
        else
        {
            if (customer is not null && order.CustomerUserId is not null && order.CustomerUserId != customer.UserId)
                throw new DomainException($"This table's open order is already for customer {order.CustomerCode}. Change the customer on the order first.");
            if (order.CustomerUserId is null && !string.IsNullOrWhiteSpace(customerName)) order.SetCustomer(customerName, phone ?? order.CustomerPhone);
            if (!string.IsNullOrWhiteSpace(note)) order.UpdateNote(note);
        }
        if (customer is not null) order.LinkCustomer(customer.UserId, customer.Code, customer.FullName, customer.Phone);
        await AddItemsAsync(order, items, ct);
        await db.SaveChangesAsync(ct);
        return order.Id;
    }

    /// <summary>Places a room service order for a guest who is staying at the resort.</summary>
    public async Task<Guid> OrderForRoomAsync(Guid bookingId, string roomNumber, string? note, IReadOnlyList<OrderItemRequest> items,
        CancellationToken ct = default)
    {
        user.Demand(DeniedOrder, Permissions.OrdersCreate);
        if (items.Count == 0) throw new DomainException("Add at least one dish to the order.");
        return await db.RunExclusiveAsync(BillingService.BillLock(bookingId), async () =>
        {
            var booking = await db.Bookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bookingId, ct) ?? throw new NotFoundException("Booking");
            if (booking.Status != BookingStatus.CheckedIn)
                throw new DomainException("Room service can only be ordered after the guest has checked in.");
            if (await BillingService.IsBilledAsync(db, bookingId, ct))
                throw new DomainException($"The final bill of booking {booking.Code} is paid, so nothing more can be charged to the room. Void that invoice first to add to it.");
            var assigned = await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId)
                .SelectMany(b => b.Rooms.SelectMany(r => r.Units.Select(u => u.RoomNumber))).ToListAsync(ct);
            if (!assigned.Contains(roomNumber)) throw new DomainException($"Room {roomNumber} is not part of booking {booking.Code}.");
            var order = FoodOrder.ForRoom(await codes.NextAsync("GVO", 6, ct), booking.Id, booking.Code, roomNumber, booking.Guest.FullName,
                booking.Guest.Phone, note, user.ToActor());
            order.SetBranch(booking.BranchId, booking.BranchName);
            db.FoodOrders.Add(order);
            await AddItemsAsync(order, items, ct);
            await db.SaveChangesAsync(ct);
            return order.Id;
        }, ct);
    }

    public async Task AddItemsAsync(Guid orderId, IReadOnlyList<OrderItemRequest> items, CancellationToken ct = default)
    {
        user.Demand(DeniedOrder, Permissions.OrdersCreate);
        var bookingId = await db.FoodOrders.AsNoTracking().Where(o => o.Id == orderId).Select(o => o.BookingId).FirstOrDefaultAsync(ct);
        await db.RunExclusiveAsync(BillingService.BillLock(bookingId ?? orderId), async () =>
        {
            var order = await LoadAsync(orderId, ct);
            await AddItemsAsync(order, items, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    private async Task AddItemsAsync(FoodOrder order, IReadOnlyList<OrderItemRequest> items, CancellationToken ct)
    {
        var ids = items.Select(i => i.DishId).Distinct().ToList();
        var dishes = await db.Dishes.AsNoTracking().Include(d => d.Category).Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        foreach (var item in items.Where(i => i.Quantity > 0))
        {
            var dish = dishes.FirstOrDefault(d => d.Id == item.DishId) ?? throw new DomainException("A selected dish is no longer on the menu.");
            order.AddItem(dish, item.Quantity, item.Remarks, dish.Category?.Station ?? PrepStation.Kitchen, user.ToActor());
        }
        await SendTicketsAsync(order, ct);
    }

    /// <summary>
    /// Sends every new dish to where it is made: a KOT for the kitchen and a BOT for the bar. Runs whenever dishes are ordered,
    /// so no order can go on without its tickets.
    /// </summary>
    private async Task SendTicketsAsync(FoodOrder order, CancellationToken ct)
    {
        foreach (var station in Enum.GetValues<PrepStation>())
        {
            if (order.UnticketedItems(station).Count == 0) continue;
            var bar = station == PrepStation.Bar;
            var code = await codes.NextAsync(bar ? "BOT" : "KOT", 6, ct);
            var items = order.IssueTicket(station, code, clock.UtcNow);
            await notifications.AddForPermissionAsync(bar ? Permissions.TicketsBar : Permissions.TicketsKitchen, order.BranchId, NotificationKind.Ticket,
                $"New {code}: {Where(order)}", string.Join(", ", items.Select(i => $"{i.Quantity} x {i.Title}")),
                "admin/restaurant/tickets", skipRolesWith: Permissions.OrdersOverride, ct: ct);
        }
    }

    /// <summary>Marks one dish served by the signed-in user.</summary>
    public async Task ServeItemAsync(Guid orderId, Guid itemId, CancellationToken ct = default)
    {
        user.Demand(DeniedServe, Permissions.OrdersServe, Permissions.OrdersOverride);
        var order = await LoadAsync(orderId, ct);
        await SendTicketsAsync(order, ct); // orders taken before tickets were automatic
        order.ServeItem(itemId, user.ToActor(), clock.UtcNow);
        NotifyServed(order);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Marks all dishes still cooking served, or only those on one ticket.</summary>
    public async Task ServeAllAsync(Guid orderId, string? ticketCode = null, CancellationToken ct = default)
    {
        user.Demand(DeniedServe, Permissions.OrdersServe, Permissions.OrdersOverride);
        var order = await LoadAsync(orderId, ct);
        await SendTicketsAsync(order, ct);
        order.ServeAll(user.ToActor(), clock.UtcNow, ticketCode);
        NotifyServed(order);
        await db.SaveChangesAsync(ct);
    }

    public async Task ReturnItemToCookingAsync(Guid orderId, Guid itemId, CancellationToken ct = default)
    {
        user.Demand(DeniedOverride, Permissions.OrdersOverride);
        var order = await LoadAsync(orderId, ct);
        order.ReturnItemToCooking(itemId);
        await NotifyOverrideAsync(order, order.Items.First(i => i.Id == itemId), "Back to cooking", ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task CancelItemAsync(Guid orderId, Guid itemId, CancellationToken ct = default)
    {
        user.Demand(DeniedOverride, Permissions.OrdersOverride);
        var order = await LoadAsync(orderId, ct);
        order.CancelItem(itemId);
        await NotifyOverrideAsync(order, order.Items.First(i => i.Id == itemId), "Cancelled", ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Tells whoever took the order once nothing is left cooking.</summary>
    private void NotifyServed(FoodOrder order)
    {
        if (order.Items.Any(i => i.Status == FoodItemStatus.Cooking)) return;
        notifications.AddForUser(order.PlacedByUserId, NotificationKind.Order, $"Order served: {Where(order)}",
            $"#{order.Code}, all dishes served. Last by {user.ToActor().Name}", $"admin/restaurant/orders/{order.Id}");
    }

    private async Task NotifyOverrideAsync(FoodOrder order, FoodOrderItem item, string what, CancellationToken ct)
    {
        var (title, message) = ($"{what}: {item.Quantity} x {item.Title}, {Where(order)}", $"#{order.Code}, by {user.ToActor().Name}");
        notifications.AddForUser(order.PlacedByUserId, NotificationKind.Order, title, message, $"admin/restaurant/orders/{order.Id}");
        await notifications.AddForPermissionAsync(item.Station == PrepStation.Bar ? Permissions.TicketsBar : Permissions.TicketsKitchen,
            order.BranchId, NotificationKind.Ticket, title, message, "admin/restaurant/tickets", skipRolesWith: Permissions.OrdersOverride, ct: ct);
    }

    private static string Where(FoodOrder o) => (o.Type == FoodOrderType.DineIn ? $"Table {o.TableTitle}" : $"Room {o.RoomNumber}") + At(o);

    private static string At(FoodOrder o) => o.BranchName is null ? "" : $" · {o.BranchName}";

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
        new(code, station, o.Code, o.Type, Where(o), o.CustomerName,
            o.Note, items.Max(i => i.TicketedAtUtc) ?? DateTime.UtcNow,
            items.Select(i => new OrderTicketLine(i.Title, i.Quantity, i.Remarks, i.Status == FoodItemStatus.Cancelled)).ToList(), reprint);

    public Task UpdateNoteAsync(Guid orderId, string? note, CancellationToken ct = default) => MutateAsync(orderId, o => o.UpdateNote(note), ct);

    /// <summary>Puts a restaurant order in the name of a registered customer, or takes it out again (null). The cashier can do it too.</summary>
    public async Task SetCustomerAsync(Guid orderId, string? customerUserId, CancellationToken ct = default)
    {
        var customer = customerUserId is null ? null : await customers.GetAsync(customerUserId, ct) ?? throw new NotFoundException("Customer");
        await MutateAsync(orderId, o =>
        {
            if (o.Type != FoodOrderType.DineIn) throw new DomainException("Room service is billed with the booking. Set the customer on the booking.");
            if (customer is null) o.UnlinkCustomer();
            else o.LinkCustomer(customer.UserId, customer.Code, customer.FullName, customer.Phone);
        }, ct, Permissions.OrdersCreate, Permissions.BillingTake);
    }

    /// <summary>Cancels an order. Its dishes are already with the kitchen or bar, so this needs a manager.</summary>
    public async Task CancelAsync(Guid orderId, string reason, string? remarks, CancellationToken ct = default)
    {
        user.Demand(DeniedOverride, Permissions.OrdersOverride);
        var order = await LoadAsync(orderId, ct);
        order.Cancel(reason, remarks);
        var (title, message) = ($"Order cancelled: {Where(order)}", $"#{order.Code}, by {user.ToActor().Name}. {reason}");
        notifications.AddForUser(order.PlacedByUserId, NotificationKind.Order, title, message, $"admin/restaurant/orders/{order.Id}");
        foreach (var station in order.Items.Where(i => i.Status == FoodItemStatus.Cooking).Select(i => i.Station).Distinct())
            await notifications.AddForPermissionAsync(station == PrepStation.Bar ? Permissions.TicketsBar : Permissions.TicketsKitchen,
                order.BranchId, NotificationKind.Ticket, title, message, "admin/restaurant/tickets", skipRolesWith: Permissions.OrdersOverride, ct: ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task ChargeToRoomAsync(Guid orderId, CancellationToken ct = default)
    {
        var bookingId = await db.FoodOrders.AsNoTracking().Where(o => o.Id == orderId).Select(o => o.BookingId).FirstOrDefaultAsync(ct);
        await db.RunExclusiveAsync(BillingService.BillLock(bookingId ?? orderId), async () =>
        {
            if (bookingId is { } id && await BillingService.IsBilledAsync(db, id, ct))
                throw new DomainException("The final bill of this booking is paid, so the order can't go on it. Settle the order by itself.");
            await MutateAsync(orderId, o => o.ChargeToRoom(), ct, Permissions.OrdersCreate, Permissions.BillingTake);
            return true;
        }, ct);
    }

    public async Task<FoodOrderRowDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var o = await db.FoodOrders.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct);
        return o is null ? null : ToRow(o);
    }

    public async Task<FoodOrderRowDto?> GetOpenForTableAsync(Guid tableId, CancellationToken ct = default)
    {
        var o = await db.FoodOrders.AsNoTracking().Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.TableId == tableId && x.Status == FoodOrderStatus.Open && x.InvoiceId == null, ct);
        return o is null ? null : ToRow(o);
    }

    /// <summary>
    /// The registered customer who reserved this table and was marked as arrived, so their order goes into their account too.
    /// Null once they have paid, because the next guests at the table are someone else.
    /// </summary>
    public async Task<string?> GetSeatedCustomerAsync(Guid tableId, CancellationToken ct = default)
    {
        var now = clock.LocalNow;
        var (from, to) = (now.AddHours(-4), now.AddHours(1));
        var days = new[] { DateOnly.FromDateTime(from), DateOnly.FromDateTime(to) };
        var arrived = await db.TableReservations.AsNoTracking()
            .Where(r => r.TableId == tableId && r.Status == TableReservationStatus.Arrived && days.Contains(r.Date)).ToListAsync(ct);
        var latest = arrived.Where(r => r.Date.ToDateTime(r.Time) >= from && r.Date.ToDateTime(r.Time) <= to).MaxBy(r => r.Date.ToDateTime(r.Time));
        if (latest?.CustomerUserId is not { } customerUserId) return null;
        var since = clock.UtcNow.AddHours(-6);
        return await db.FoodOrders.AnyAsync(o => o.TableId == tableId && o.CustomerUserId == customerUserId && o.Status == FoodOrderStatus.Paid && o.CreatedAtUtc >= since, ct)
            ? null : customerUserId;
    }

    public async Task<PagedResult<FoodOrderRowDto>> ListAsync(FoodOrderType? type, FoodOrderStatus? status, string? search, int page,
        int pageSize, Guid? branchId = null, CancellationToken ct = default)
    {
        var q = db.FoodOrders.AsNoTracking();
        if (type is not null) q = q.Where(o => o.Type == type);
        if (branchId is not null) q = q.Where(o => o.BranchId == branchId);
        if (status is not null) q = q.Where(o => o.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(o => o.Code.ToLower().Contains(s) || (o.CustomerName != null && o.CustomerName.ToLower().Contains(s))
                             || (o.CustomerCode != null && o.CustomerCode.ToLower().Contains(s))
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
        (o.Type == FoodOrderType.DineIn ? o.TableTitle : $"Room {o.RoomNumber}") + At(o), o.Note, o.Status, o.Total,
        o.Items.OrderBy(i => i.Title).Select(i => new FoodOrderItemDto(i.Id, i.Title, i.Quantity, i.Rate, i.LineTotal, i.Status, i.Remarks,
            i.Station, i.TicketCode, i.TicketedAtUtc, i.AddedByName, i.ServedByName, i.ServedAtUtc)).ToList(),
        o.BookingCode, o.BookingId, o.PlacedByName) { CustomerUserId = o.CustomerUserId, CustomerCode = o.CustomerCode };

    private async Task<FoodOrder> LoadAsync(Guid id, CancellationToken ct) =>
        await db.FoodOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id, ct) ?? throw new NotFoundException("Order");

    private async Task MutateAsync(Guid id, Action<FoodOrder> action, CancellationToken ct, params string[] anyOf)
    {
        user.Demand(DeniedOrder, anyOf.Length > 0 ? anyOf : [Permissions.OrdersCreate]);
        var order = await LoadAsync(id, ct);
        action(order);
        await db.SaveChangesAsync(ct);
    }
}
