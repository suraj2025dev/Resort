using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Restaurant;

namespace GodValley.Application.Features.Customers;

/// <summary>One payment by a customer: an advance for a stay, or a bill.</summary>
/// <param name="AtUtc">Null for advances from before payments were kept with their date.</param>
/// <param name="Amount">What was paid with this transaction; an advance is not counted again in the final bill.</param>
/// <param name="IsVoid">The bill was cancelled by the resort, so its amount doesn't count.</param>
public sealed record CustomerTransaction(DateTime? AtUtc, string Title, string Reference, string? BranchName, decimal Amount,
    PaymentMethod? Method, bool IsVoid, string? Note, Guid? BookingId, Guid? OrderId, Guid? InvoiceId);

/// <summary>Everything a registered customer did at the resort, newest first.</summary>
/// <param name="BillsKnown">False for staff who may not see bills.</param>
public sealed record CustomerHistory(IReadOnlyList<Booking> Stays, IReadOnlyList<TableReservation> Tables, IReadOnlyList<FoodOrder> Orders,
    IReadOnlyList<Invoice> Invoices, bool BillsKnown = true)
{
    public static readonly CustomerHistory Empty = new([], [], [], []);

    public IReadOnlyList<CustomerTransaction> Transactions { get; } =
        Stays.SelectMany(b => Advances(b, Invoices, BillsKnown)).Concat(Invoices.Select(Bill))
            .OrderByDescending(t => t.AtUtc ?? DateTime.MinValue).ToList();

    public decimal TotalPaid => Transactions.Where(t => !t.IsVoid).Sum(t => t.Amount);

    public IReadOnlyList<Booking> UpcomingStays(DateOnly today) =>
        Stays.Where(b => b.IsActive && b.Stay.CheckOut >= today).OrderBy(b => b.Stay.CheckIn).ToList();

    public IReadOnlyList<Booking> PastStays(DateOnly today) => Stays.Except(UpcomingStays(today)).ToList();

    public IReadOnlyList<TableReservation> UpcomingTables(DateTime nowLocal) =>
        Tables.Where(t => IsUpcoming(t, nowLocal)).OrderBy(t => t.Date).ThenBy(t => t.Time).ToList();

    /// <summary>A table is kept for a while after its time, so a guest who is a little late still sees it.</summary>
    public static bool IsUpcoming(TableReservation t, DateTime nowLocal) => t.IsActive && t.Date.ToDateTime(t.Time) + TableReservation.SlotLength > nowLocal;

    /// <summary>Food charged to the room of a stay, or ordered during it.</summary>
    public IReadOnlyList<FoodOrder> OrdersOf(Booking stay) => Orders.Where(o => o.BookingId == stay.Id).OrderBy(o => o.CreatedAtUtc).ToList();

    public IReadOnlyList<FoodOrder> RestaurantOrders => Orders.Where(o => o.BookingId is null).ToList();

    /// <summary>
    /// The reservation a restaurant order was made on, which tells how many guests there were: the same table, from an hour
    /// before the reserved time until four hours after it.
    /// </summary>
    public TableReservation? ReservationOf(FoodOrder order, Func<DateTime, DateTime> toLocal)
    {
        if (order.TableId is null) return null;
        var at = toLocal(order.CreatedAtUtc);
        return Tables.Where(t => t.TableId == order.TableId && t.Status is not (TableReservationStatus.Cancelled or TableReservationStatus.NoShow))
            .Select(t => (Table: t, After: at - t.Date.ToDateTime(t.Time)))
            .Where(x => x.After >= TimeSpan.FromHours(-1) && x.After <= TimeSpan.FromHours(4))
            .OrderBy(x => x.After.Duration()).Select(x => x.Table).FirstOrDefault();
    }

    public IReadOnlyList<Invoice> BillsOf(Booking stay) => Invoices.Where(i => i.BookingId == stay.Id).ToList();
    public IReadOnlyList<Invoice> BillsOf(FoodOrder order) =>
        Invoices.Where(i => i.FoodOrderId == order.Id || (order.InvoiceId is not null && i.Id == order.InvoiceId)).ToList();
    public IReadOnlyList<CustomerTransaction> PaymentsFor(Booking stay) => Transactions.Where(t => t.BookingId == stay.Id).Reverse().ToList();

    private static IEnumerable<CustomerTransaction> Advances(Booking b, IReadOnlyList<Invoice> invoices, bool billsKnown)
    {
        var note = b.Status == BookingStatus.Cancelled ? "Booking cancelled" : null;
        foreach (var p in b.Payments)
            yield return new(p.PaidAtUtc, "Advance for the stay", b.Code, b.BranchName, p.Amount, p.Method, false, note, b.Id, null, null);

        // The final bill marks the whole stay as paid but keeps how much of it was the advance.
        var bill = invoices.Where(i => i.BookingId == b.Id && i.Status == InvoiceStatus.Paid).MaxBy(i => i.IssuedAtUtc);
        // Without the bills, a settled stay can't be told from one with a large advance.
        if (!billsKnown) yield break;
        var undated = (bill?.AdvancePaid ?? b.AmountPaid) - b.Payments.Sum(p => p.Amount);
        if (undated > 0) yield return new(null, "Advance for the stay", b.Code, b.BranchName, undated, null, false, note, b.Id, null, null);
    }

    private static CustomerTransaction Bill(Invoice i)
    {
        var isVoid = i.Status == InvoiceStatus.Void;
        return new(i.IssuedAtUtc, i.Kind == InvoiceKind.Resort ? "Final bill of the stay" : "Restaurant bill", i.InvoiceNumber, i.BranchName, i.AmountDue,
            i.PaymentMethod, isVoid,
            isVoid ? "Cancelled bill, not counted" : i.AdvancePaid > 0 ? $"Bill of NPR {i.GrandTotal:N2} less the advance" : null,
            i.BookingId, i.FoodOrderId, i.Id);
    }
}

public enum VisitKind { Stay, Table, Order }

/// <summary>A visit that is in nobody's account but was made with this customer's email or contact number.</summary>
public sealed record UnlinkedVisit(VisitKind Kind, Guid Id, string Code, string? GuestName, string? Contact, DateOnly Date, string Summary);

/// <summary>What staff see of a customer. Lists they have no access to are empty and named in <paramref name="Hidden"/>.</summary>
public sealed record CustomerFile(CustomerDto Customer, DateTime JoinedAtUtc, CustomerHistory History, IReadOnlyList<UnlinkedVisit> Unlinked,
    IReadOnlyList<string> Hidden, bool OwnBranchOnly);
