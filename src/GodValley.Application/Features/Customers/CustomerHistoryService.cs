using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Restaurant;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Customers;

/// <summary>
/// The stays, table reservations, orders and bills of one registered customer. They belong to an account when the customer was
/// signed in, proved the booking is theirs, or staff put it there. Nothing is matched on email or phone by itself, because
/// signing up verifies neither: anyone could otherwise read a stranger's history by registering with their number.
/// </summary>
public class CustomerHistoryService(IAppDbContext db, ICurrentUser user, IClock clock, ICustomerDirectory customers, IIdentityService identity)
{
    private const string Denied = "You don't have access to customer accounts.";

    /// <summary>The signed-in customer's own history.</summary>
    public Task<CustomerHistory> GetMineAsync(CancellationToken ct = default) =>
        user.UserId is { } id ? LoadAsync(id, true, true, true, true, ct) : Task.FromResult(CustomerHistory.Empty);

    /// <summary>One of the signed-in customer's own bills, to read or print.</summary>
    public async Task<Invoice?> GetMyInvoiceAsync(Guid id, CancellationToken ct = default) => user.UserId is not { } userId ? null
        : await Invoices(userId).Include(i => i.Lines).Include(i => i.Charges).FirstOrDefaultAsync(i => i.Id == id, ct);

    /// <summary>A customer with everything they did here, as far as the staff member may see bookings, orders and bills.</summary>
    public async Task<CustomerFile> GetForStaffAsync(string customerUserId, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.CustomersManage);
        var customer = await customers.GetAsync(customerUserId, ct) ?? throw new NotFoundException("Customer");
        var joined = (await identity.GetProfileAsync(customerUserId))!.CreatedAtUtc;
        var (stays, tables, orders, bills) = (user.Can(Permissions.BookingsView), user.Can(Permissions.TablesManage),
            user.Can(Permissions.OrdersView), user.Can(Permissions.InvoicesView));
        var hidden = new[] { (stays, "hotel bookings"), (tables, "table reservations"), (orders, "food orders"), (bills, "bills") }
            .Where(x => !x.Item1).Select(x => x.Item2).ToList();
        return new CustomerFile(customer, joined, await LoadAsync(customerUserId, stays, tables, orders, bills, ct),
            await UnlinkedAsync(customer, stays, tables, orders, ct), hidden, user.IsBranchLimited);
    }

    /// <summary>Puts a visit in the customer's account, also when it is long over. Its bills keep the name they were issued in.</summary>
    public async Task AddToAccountAsync(string customerUserId, VisitKind kind, Guid id, CancellationToken ct = default)
    {
        DemandFor(kind);
        var customer = await customers.GetAsync(customerUserId, ct) ?? throw new NotFoundException("Customer");
        await ChangeAsync(kind, id, null, customer, ct);
    }

    /// <summary>Takes a visit that was added by mistake out of the customer's account.</summary>
    public Task RemoveFromAccountAsync(string customerUserId, VisitKind kind, Guid id, CancellationToken ct = default)
    {
        DemandFor(kind);
        return ChangeAsync(kind, id, customerUserId, null, ct);
    }

    private void DemandFor(VisitKind kind)
    {
        user.Demand(Denied, Permissions.CustomersManage);
        user.Demand(Denied, kind switch { VisitKind.Stay => Permissions.BookingsView, VisitKind.Table => Permissions.TablesManage, _ => Permissions.OrdersView });
    }

    private async Task ChangeAsync(VisitKind kind, Guid id, string? from, CustomerDto? to, CancellationToken ct)
    {
        switch (kind)
        {
            case VisitKind.Stay:
                var booking = await db.Bookings.FirstOrDefaultAsync(b => b.Id == id && b.CustomerUserId == from, ct) ?? throw new NotFoundException("Booking");
                if (to is null) booking.UnlinkCustomer(); else booking.LinkToCustomer(to.UserId, to.Code);
                break;
            case VisitKind.Table:
                (await db.TableReservations.FirstOrDefaultAsync(r => r.Id == id && r.CustomerUserId == from, ct) ?? throw new NotFoundException("Reservation"))
                    .SetAccount(to?.UserId, to?.Code);
                break;
            default:
                (await db.FoodOrders.FirstOrDefaultAsync(o => o.Id == id && o.CustomerUserId == from, ct) ?? throw new NotFoundException("Order"))
                    .SetAccount(to?.UserId, to?.Code);
                break;
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<CustomerHistory> LoadAsync(string userId, bool stays, bool tables, bool orders, bool bills, CancellationToken ct) => new(
        !stays ? [] : await db.Bookings.AsNoTracking().Where(b => b.CustomerUserId == userId)
            .Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services).Include(b => b.Payments)
            .OrderByDescending(b => b.Stay.CheckIn).ThenByDescending(b => b.CreatedAtUtc).ToListAsync(ct),
        !tables ? [] : await db.TableReservations.AsNoTracking().Where(r => r.CustomerUserId == userId)
            .OrderByDescending(r => r.Date).ThenByDescending(r => r.Time).ToListAsync(ct),
        !orders ? [] : await db.FoodOrders.AsNoTracking()
            .Where(o => o.CustomerUserId == userId || db.Bookings.Any(b => b.Id == o.BookingId && b.CustomerUserId == userId))
            .Include(o => o.Items).OrderByDescending(o => o.CreatedAtUtc).ToListAsync(ct),
        !bills ? [] : await Invoices(userId).Include(i => i.Lines).Include(i => i.Charges)
            .OrderByDescending(i => i.IssuedAtUtc).ToListAsync(ct), bills);

    /// <summary>
    /// A bill belongs to whoever the booking or order it settles belongs to now, so it moves along when staff correct a wrong
    /// link after it was paid.
    /// </summary>
    private IQueryable<Invoice> Invoices(string userId) => db.Invoices.AsNoTracking().Where(i => i.Status != InvoiceStatus.Draft
        && (db.Bookings.Any(b => b.Id == i.BookingId && b.CustomerUserId == userId)
            || db.FoodOrders.Any(o => o.Id == i.FoodOrderId && (o.CustomerUserId == userId
                || (o.CustomerUserId == null && db.Bookings.Any(b => b.Id == o.BookingId && b.CustomerUserId == userId))))));

    private async Task<IReadOnlyList<UnlinkedVisit>> UnlinkedAsync(CustomerDto c, bool stays, bool tables, bool orders, CancellationToken ct)
    {
        const int max = 20;
        var email = string.IsNullOrWhiteSpace(c.Email) ? null : c.Email.Trim().ToLower();
        var phone = CustomerSearch.Parse(c.Phone)?.PhoneEnding;
        if (email is null && phone is null) return [];
        var found = new List<UnlinkedVisit>();
        if (stays)
            found.AddRange((await db.Bookings.AsNoTracking().Include(b => b.Rooms).Where(b => b.CustomerUserId == null
                    && ((email != null && b.Guest.Email != null && b.Guest.Email.ToLower() == email)
                        || (phone != null && b.Guest.Phone != null && b.Guest.Phone.Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "").Replace(".", "").EndsWith(phone))))
                .OrderByDescending(b => b.Stay.CheckIn).Take(max).ToListAsync(ct))
                .Select(b => new UnlinkedVisit(VisitKind.Stay, b.Id, b.Code, b.Guest.FullName, Contact(b.Guest.Phone, b.Guest.Email), b.Stay.CheckIn,
                    $"{b.Nights} night(s), " + string.Join(", ", b.Rooms.Select(r => $"{r.Quantity} x {r.RoomName}")))));
        if (tables)
            found.AddRange((await db.TableReservations.AsNoTracking().Where(r => r.CustomerUserId == null
                    && ((email != null && r.Guest.Email != null && r.Guest.Email.ToLower() == email)
                        || (phone != null && r.Guest.Phone != null && r.Guest.Phone.Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "").Replace(".", "").EndsWith(phone))))
                .OrderByDescending(r => r.Date).Take(max).ToListAsync(ct))
                .Select(r => new UnlinkedVisit(VisitKind.Table, r.Id, r.Code, r.Guest.FullName, Contact(r.Guest.Phone, r.Guest.Email), r.Date,
                    $"Table {r.TableTitle} at {r.Time:h:mm tt}, {r.Guests} guest(s)")));
        // Room service follows its booking.
        if (orders && phone is not null)
            found.AddRange((await db.FoodOrders.AsNoTracking().Include(o => o.Items).Where(o => o.CustomerUserId == null && o.BookingId == null
                    && o.CustomerPhone != null && o.CustomerPhone.Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "").Replace(".", "").EndsWith(phone))
                .OrderByDescending(o => o.CreatedAtUtc).Take(max).ToListAsync(ct))
                .Select(o => new UnlinkedVisit(VisitKind.Order, o.Id, o.Code, o.CustomerName, o.CustomerPhone, DateOnly.FromDateTime(clock.ToLocal(o.CreatedAtUtc)),
                    $"{o.TableTitle}, NPR {o.Total:N2}")));
        return found.OrderByDescending(v => v.Date).ToList();
    }

    private static string Contact(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}
