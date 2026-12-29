using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Customers;
using GodValley.Application.Features.Settings;
using GodValley.Application.Features.Notifications;
using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Notifications;
using GodValley.Domain.Restaurant;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Billing;

public class ChargeInput
{
    [Required] public string Description { get; set; } = "";
    [Range(0.01, 10_000_000)] public decimal Amount { get; set; }
}

public class PaymentCommand
{
    public Guid SourceId { get; set; }
    [Range(0, 100)] public decimal DiscountPercent { get; set; }
    public List<ChargeInput> Charges { get; set; } = [];
    public string? BillToName { get; set; }
    public string? BillToPhone { get; set; }
    public string? BillToAddress { get; set; }
    public string? BillToPan { get; set; }
    public string? Remarks { get; set; }
    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;
    public decimal Tendered { get; set; }
}

public sealed record InvoiceRowDto(Guid Id, string InvoiceNumber, InvoiceKind Kind, string Reference, string BillTo, DateTime IssuedAtUtc,
    decimal GrandTotal, decimal AmountDue, PaymentMethod Method, InvoiceStatus Status, string? IssuedBy, string? BranchName);

public sealed record RevenueSummaryDto(decimal ResortRevenue, decimal RestaurantRevenue, decimal Vat, decimal ServiceCharge, int InvoiceCount,
    IReadOnlyList<DailyRevenueDto> Daily);

public sealed record DailyRevenueDto(DateOnly Date, decimal Resort, decimal Restaurant);

/// <summary>Builds and settles invoices for resort stays and restaurant orders.</summary>
public class BillingService(IAppDbContext db, SettingsService settings, ICodeGenerator codes, IClock clock, ICurrentUser user,
    NotificationService notifications, ICustomerDirectory customers)
{
    private const string Denied = "You don't have access to take payments.";

    /// <summary>
    /// Held while a booking or order is billed, and while anything changes what is on its bill, so two people can't settle the
    /// same bill and nothing is added to it halfway.
    /// </summary>
    internal static string BillLock(Guid sourceId) => "bill-" + sourceId;

    /// <summary>Whether the final bill of a booking is paid. A voided bill doesn't count.</summary>
    public Task<bool> IsBilledAsync(Guid bookingId, CancellationToken ct = default) => IsBilledAsync(db, bookingId, ct);

    internal static Task<bool> IsBilledAsync(IAppDbContext db, Guid bookingId, CancellationToken ct) =>
        db.Invoices.AnyAsync(i => i.BookingId == bookingId && i.Status == InvoiceStatus.Paid, ct);

    /// <summary>
    /// Stops a bill from being settled while its open orders still have dishes cooking. Checked before an invoice
    /// number is used up; the order itself enforces the same rule.
    /// </summary>
    private async Task EnsureServedAsync(System.Linq.Expressions.Expression<Func<FoodOrder, bool>> orders, CancellationToken ct)
    {
        foreach (var o in await db.FoodOrders.AsNoTracking().Include(o => o.Items).Where(orders).Where(o => o.Status == FoodOrderStatus.Open).ToListAsync(ct))
            o.EnsureAllServed();
    }

    /// <summary>Builds an unsaved invoice for a stay, including room service charged to the room.</summary>
    public async Task<Invoice> PreviewResortAsync(PaymentCommand cmd, CancellationToken ct = default)
    {
        var (invoice, _, _) = await BuildResortAsync("PREVIEW", cmd, tracked: false, ct);
        return invoice;
    }

    public async Task<Guid> PayResortAsync(PaymentCommand cmd, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.BillingTake);
        return await db.RunExclusiveAsync(BillLock(cmd.SourceId), async () =>
        {
            await EnsureServedAsync(o => o.BookingId == cmd.SourceId, ct);
            var number = await codes.NextAsync("INV", 6, ct);
            var (invoice, booking, orders) = await BuildResortAsync(number, cmd, tracked: true, ct);
            invoice.Pay(cmd.Method, cmd.Tendered, user.DisplayName ?? user.UserName, clock.UtcNow);
            db.Invoices.Add(invoice);
            booking.MarkSettled(cmd.Method);
            foreach (var o in orders)
            {
                if (o.Status == FoodOrderStatus.Open)
                {
                    if (o.Items.All(i => i.Status == FoodItemStatus.Cancelled)) { o.Cancel("Empty order closed at check-out", null); continue; }
                    o.ChargeToRoom();
                }
                o.MarkSettledWithRoomBill(invoice.Id);
            }
            await db.SaveChangesAsync(ct);
            return invoice.Id;
        }, ct);
    }

    private async Task<(Invoice, Booking, List<FoodOrder>)> BuildResortAsync(string number, PaymentCommand cmd, bool tracked, CancellationToken ct)
    {
        var bookingQuery = db.Bookings.Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services);
        var booking = await (tracked ? bookingQuery : bookingQuery.AsNoTracking()).FirstOrDefaultAsync(b => b.Id == cmd.SourceId, ct)
                      ?? throw new NotFoundException("Booking");
        if (booking.Status == BookingStatus.Cancelled) throw new DomainException("This booking was cancelled.");
        if (await IsBilledAsync(booking.Id, ct))
            throw new DomainException("This booking has already been billed.");

        var ordersQuery = db.FoodOrders.Include(o => o.Items)
            .Where(o => o.BookingId == booking.Id && (o.Status == FoodOrderStatus.ChargedToRoom || o.Status == FoodOrderStatus.Open));
        var orders = await (tracked ? ordersQuery : ordersQuery.AsNoTracking()).ToListAsync(ct);

        var billTo = ContactDetails.Create(Pick(cmd.BillToName, booking.Guest.FullName)!, booking.Guest.Email,
            Pick(cmd.BillToPhone, booking.Guest.Phone), Pick(cmd.BillToAddress, booking.Guest.Address), booking.Guest.Country,
            booking.Guest.City, booking.Guest.ZipCode, null, cmd.BillToPan);
        var invoice = Invoice.Draft(number, InvoiceKind.Resort, booking.Code, billTo,
            // The rates the guest was quoted, even if the settings changed since.
            new TaxPolicy(booking.ServiceChargeRate, booking.VatRate), bookingId: booking.Id);
        invoice.SetBranch(booking.BranchId, booking.BranchName);
        invoice.SetCustomer(booking.CustomerUserId, booking.CustomerCode);

        foreach (var r in booking.Rooms)
        {
            var numbers = r.RoomNumbers.Length > 0 ? $" ({r.RoomNumbers})" : "";
            if (r.PackageQuantity > 0)
                invoice.AddLine("Resort", $"{r.RoomName}{numbers}, {booking.Nights} night(s), included in the package", r.PackageQuantity * booking.Nights, 0);
            if (r.ChargedQuantity > 0)
                invoice.AddLine("Resort", $"{r.RoomName}{(r.PackageQuantity > 0 ? ", extra room" : numbers)}, {booking.Nights} night(s)", r.ChargedQuantity * booking.Nights, r.RatePerNight);
        }
        if (booking.HasPackage && booking.PackageItems.Count == 0)
            invoice.AddLine("Resort", $"Package: {booking.PackageTitle}", booking.PackageGuests, booking.PackageRatePerPerson);
        else if (booking.HasPackage)
        {
            var text = $"Package: {booking.PackageTitle} ({booking.PackageContents})";
            invoice.AddLine("Resort", text.Length > 300 ? text[..299] + "…" : text, 1, booking.PackageTotal);
        }
        foreach (var s in booking.Services)
            invoice.AddLine("Resort", s.Title, s.BillableUnits, s.Rate);
        foreach (var item in orders.SelectMany(o => o.Items).Where(i => i.Status != FoodItemStatus.Cancelled))
            invoice.AddLine("Restaurant", item.Title, item.Quantity, item.Rate);

        foreach (var c in cmd.Charges.Where(c => c.Amount > 0)) invoice.AddCharge(c.Description, c.Amount);
        invoice.SetDiscount(cmd.DiscountPercent);
        invoice.SetAdvancePaid(booking.AmountPaid);
        invoice.SetRemarks(cmd.Remarks);
        return (invoice, booking, orders);
    }

    public async Task<Invoice> PreviewRestaurantAsync(PaymentCommand cmd, CancellationToken ct = default)
    {
        var (invoice, _) = await BuildRestaurantAsync("PREVIEW", cmd, tracked: false, ct);
        return invoice;
    }

    public async Task<Guid> PayRestaurantAsync(PaymentCommand cmd, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.BillingTake);
        return await db.RunExclusiveAsync(BillLock(cmd.SourceId), async () =>
        {
            await EnsureServedAsync(o => o.Id == cmd.SourceId, ct);
            var number = await codes.NextAsync("INV", 6, ct);
            var (invoice, order) = await BuildRestaurantAsync(number, cmd, tracked: true, ct);
            invoice.Pay(cmd.Method, cmd.Tendered, user.DisplayName ?? user.UserName, clock.UtcNow);
            db.Invoices.Add(invoice);
            order.MarkPaid(invoice.Id);
            notifications.AddForUser(order.PlacedByUserId, NotificationKind.Order, $"Bill paid: {order.TableTitle ?? "Room " + order.RoomNumber}",
                $"#{order.Code}, NPR {invoice.GrandTotal:N2}. Settled by {user.ToActor().Name}", $"admin/restaurant/orders/{order.Id}");
            await db.SaveChangesAsync(ct);
            return invoice.Id;
        }, ct);
    }

    private async Task<(Invoice, FoodOrder)> BuildRestaurantAsync(string number, PaymentCommand cmd, bool tracked, CancellationToken ct)
    {
        var q = db.FoodOrders.Include(o => o.Items);
        var order = await (tracked ? q : q.AsNoTracking()).FirstOrDefaultAsync(o => o.Id == cmd.SourceId, ct) ?? throw new NotFoundException("Order");
        if (order.Status != FoodOrderStatus.Open) throw new DomainException($"This order is {order.Status} and cannot be billed again.");
        order.EnsureHasItems();
        var name = Pick(cmd.BillToName, order.CustomerName) ?? "Walk-in guest";
        // An order only keeps the customer's name and phone; the rest comes from the account.
        var account = await customers.GetAsync(order.CustomerUserId, ct);
        var billTo = ContactDetails.Create(name, account?.Email, Pick(cmd.BillToPhone, order.CustomerPhone), Pick(cmd.BillToAddress, account?.Address),
            account?.Country, account?.City, account?.ZipCode, panVatNumber: cmd.BillToPan);
        var invoice = Invoice.Draft(number, InvoiceKind.Restaurant, $"{order.Code} / {order.TableTitle ?? "Room " + order.RoomNumber}", billTo,
            await settings.GetTaxPolicyAsync(ct), foodOrderId: order.Id);
        invoice.SetBranch(order.BranchId, order.BranchName);
        invoice.SetCustomer(order.CustomerUserId, order.CustomerCode);
        foreach (var item in order.Items.Where(i => i.Status != FoodItemStatus.Cancelled))
            invoice.AddLine("Restaurant", item.Title, item.Quantity, item.Rate);
        foreach (var c in cmd.Charges.Where(c => c.Amount > 0)) invoice.AddCharge(c.Description, c.Amount);
        invoice.SetDiscount(cmd.DiscountPercent);
        invoice.SetRemarks(cmd.Remarks);
        return (invoice, order);
    }

    public Task<Invoice?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.Invoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Charges).FirstOrDefaultAsync(i => i.Id == id, ct);

    public async Task<PagedResult<InvoiceRowDto>> ListAsync(InvoiceKind? kind, DateOnly? from, DateOnly? to, string? search, int page,
        int pageSize, Guid? branchId = null, CancellationToken ct = default)
    {
        var q = db.Invoices.AsNoTracking().Where(i => i.Status != InvoiceStatus.Draft);
        if (branchId is not null) q = q.Where(i => i.BranchId == branchId);
        if (kind is not null) q = q.Where(i => i.Kind == kind);
        if (from is not null) { var f = from.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-6); q = q.Where(i => i.IssuedAtUtc >= f); }
        if (to is not null) { var t = to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc); q = q.Where(i => i.IssuedAtUtc < t); }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(i => i.InvoiceNumber.ToLower().Contains(s) || i.Reference.ToLower().Contains(s) || i.BillTo.FullName.ToLower().Contains(s)
                             || (i.CustomerCode != null && i.CustomerCode.ToLower().Contains(s)));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(i => i.IssuedAtUtc).Page(page, pageSize)
            .Select(i => new InvoiceRowDto(i.Id, i.InvoiceNumber, i.Kind, i.Reference, i.BillTo.FullName, i.IssuedAtUtc, i.GrandTotal,
                i.GrandTotal - i.AdvancePaid, i.PaymentMethod, i.Status, i.IssuedBy, i.BranchName))
            .ToListAsync(ct);
        return new PagedResult<InvoiceRowDto>(rows, total, page, pageSize);
    }

    public async Task VoidAsync(Guid id, string reason, CancellationToken ct = default)
    {
        user.Demand("You don't have access to void invoices.", Permissions.InvoicesVoid);
        var source = await db.Invoices.AsNoTracking().Where(i => i.Id == id).Select(i => i.BookingId ?? i.FoodOrderId).FirstOrDefaultAsync(ct);
        await db.RunExclusiveAsync(BillLock(source ?? id), async () =>
        {
            var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("Invoice");
            invoice.Void(reason);
            if (invoice.BookingId is { } bookingId) await ReopenResortBillAsync(invoice, bookingId, ct);
            else if (invoice.FoodOrderId is { } orderId) await ReopenOrderAsync(invoice, orderId, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    /// <summary>Lets the stay be billed again: only the advance counts as paid, and the room-service orders are back on the room.</summary>
    private async Task ReopenResortBillAsync(Invoice invoice, Guid bookingId, CancellationToken ct)
    {
        // Older data can hold two paid invoices for one booking. Voiding the extra one leaves the booking settled by the other.
        if (await db.Invoices.AnyAsync(i => i.BookingId == bookingId && i.Id != invoice.Id && i.Status == InvoiceStatus.Paid, ct)) return;
        var booking = await db.Bookings.Include(b => b.Rooms).Include(b => b.Services).FirstOrDefaultAsync(b => b.Id == bookingId, ct);
        booking?.ReopenBill(invoice.AdvancePaid);
        // By booking and not by invoice, because an order settled twice only remembers the last invoice.
        foreach (var o in await db.FoodOrders.Where(o => o.BookingId == bookingId && o.Status == FoodOrderStatus.Paid && o.InvoiceId != null).ToListAsync(ct))
            if (!await db.Invoices.AnyAsync(i => i.FoodOrderId == o.Id && i.Status == InvoiceStatus.Paid, ct)) o.ReopenOnRoomBill();
    }

    /// <summary>Lets a restaurant order be corrected and billed again, or cancelled.</summary>
    private async Task ReopenOrderAsync(Invoice invoice, Guid orderId, CancellationToken ct)
    {
        // As with stays, older data can hold two paid invoices for one order.
        if (await db.Invoices.AnyAsync(i => i.FoodOrderId == orderId && i.Id != invoice.Id && i.Status == InvoiceStatus.Paid, ct)) return;
        var order = await db.FoodOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order?.Status == FoodOrderStatus.Paid) order.Reopen();
    }

    /// <summary>Revenue from paid invoices between two resort-local dates (inclusive).</summary>
    public async Task<RevenueSummaryDto> RevenueAsync(DateOnly from, DateOnly to, Guid? branchId = null, CancellationToken ct = default)
    {
        var fromUtc = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-6);
        var toUtc = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var invoices = await db.Invoices.AsNoTracking()
            .Where(i => i.Status == InvoiceStatus.Paid && i.IssuedAtUtc >= fromUtc && i.IssuedAtUtc < toUtc)
            .Where(i => branchId == null || i.BranchId == branchId)
            .Select(i => new { i.Kind, i.GrandTotal, i.Vat, i.ServiceCharge, i.IssuedAtUtc })
            .ToListAsync(ct);
        var inRange = invoices.Select(i => new { i.Kind, i.GrandTotal, i.Vat, i.ServiceCharge, Date = DateOnly.FromDateTime(clock.ToLocal(i.IssuedAtUtc)) })
            .Where(i => i.Date >= from && i.Date <= to).ToList();
        var daily = inRange.GroupBy(i => i.Date).OrderBy(g => g.Key)
            .Select(g => new DailyRevenueDto(g.Key, g.Where(i => i.Kind == InvoiceKind.Resort).Sum(i => i.GrandTotal),
                g.Where(i => i.Kind == InvoiceKind.Restaurant).Sum(i => i.GrandTotal))).ToList();
        return new RevenueSummaryDto(inRange.Where(i => i.Kind == InvoiceKind.Resort).Sum(i => i.GrandTotal),
            inRange.Where(i => i.Kind == InvoiceKind.Restaurant).Sum(i => i.GrandTotal), inRange.Sum(i => i.Vat),
            inRange.Sum(i => i.ServiceCharge), inRange.Count, daily);
    }

    private static string? Pick(string? preferred, string? fallback) => string.IsNullOrWhiteSpace(preferred) ? fallback : preferred.Trim();
}
