using GodValley.Application.Common;
using GodValley.Application.Features.Billing;
using GodValley.Application.Features.Bookings;
using GodValley.Application.Features.Customers;
using GodValley.Application.Features.Restaurant;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Restaurant;
using GodValley.Infrastructure.Identity;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Tests;

public class CustomerHistoryTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    private static int people = 500;

    private async Task<CustomerDto> RegisterAsync(string? email = null, string? phone = null)
    {
        var n = Interlocked.Increment(ref people);
        email ??= $"customer{n}@example.test";
        var u = new ApplicationUser { UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email, NormalizedEmail = email.ToUpperInvariant(),
            FullName = $"Customer {n}", PhoneNumber = phone, CustomerCode = $"GVC{n:000000}" };
        await resort.Do(async (AppDbContext db) => { db.Add(u); await db.SaveChangesAsync(); });
        return (await resort.Do((ICustomerDirectory d) => d.GetAsync(u.Id)))!;
    }

    private async Task<DiningTable> AddTableAsync() => await resort.Do(async (AppDbContext db) =>
    {
        var n = Interlocked.Increment(ref people);
        var t = new DiningTable($"History table {n}", $"HT{n}", 4);
        db.Add(t);
        await db.SaveChangesAsync();
        return t;
    });

    private async Task<Guid> OrderAsync(Guid table, string? customerUserId, string? phone = null)
    {
        var id = await resort.Do((FoodOrderService s) => s.OrderForTableAsync(table, null, phone, null, [new OrderItemRequest(resort.DishId, 2)], customerUserId));
        await resort.Do((FoodOrderService s) => s.ServeAllAsync(id));
        return id;
    }

    private Task<CustomerHistory> HistoryOf(CustomerDto c) => resort.AsStaff(c.UserId, (CustomerHistoryService s) => s.GetMineAsync());
    private Task<CustomerFile> FileOf(CustomerDto c) => resort.Do((CustomerHistoryService s) => s.GetForStaffAsync(c.UserId));
    private Task<Guid> PayStay(Guid id) => resort.Do((BillingService s) => s.PayResortAsync(new PaymentCommand { SourceId = id, Method = PaymentMethod.Card }));
    private Task<Guid> PayOrder(Guid id) => resort.Do((BillingService s) => s.PayRestaurantAsync(new PaymentCommand { SourceId = id, Method = PaymentMethod.Cash, Tendered = 5000 }));

    [Fact]
    public async Task A_stay_shows_with_its_room_service_and_every_payment()
    {
        var c = await RegisterAsync();
        var stay = await resort.StayAsync(advance: _ => 1000);
        await resort.Do((BookingService s) => s.SetCustomerAsync(stay.Id, c.UserId));
        await resort.RoomServiceAsync(stay);

        var before = await HistoryOf(c);
        Assert.Equal(1000, Assert.Single(before.Transactions).Amount);
        Assert.Single(before.UpcomingStays(resort.Today));

        await PayStay(stay.Id);
        var h = await HistoryOf(c);
        var bill = Assert.Single(h.BillsOf(h.Stays[0]));
        Assert.Single(h.OrdersOf(h.Stays[0]));
        Assert.Equal(2, h.Transactions.Count);
        Assert.All(h.Transactions, t => Assert.NotNull(t.AtUtc));
        Assert.Equal(bill.GrandTotal, h.TotalPaid); // the advance is not counted twice
        Assert.Contains(bill.Lines, l => l.Section == "Restaurant");
    }

    [Fact]
    public async Task A_voided_bill_is_shown_but_not_counted()
    {
        var c = await RegisterAsync();
        var order = await OrderAsync((await AddTableAsync()).Id, c.UserId);
        var first = await PayOrder(order);
        await resort.Do((BillingService s) => s.VoidAsync(first, "Wrong name"));
        await PayOrder(order);

        var h = await HistoryOf(c);
        Assert.Equal(2, h.Transactions.Count);
        Assert.Equal(h.Transactions.Single(t => !t.IsVoid).Amount, h.TotalPaid);
    }

    [Fact]
    public async Task An_advance_from_before_payments_were_kept_has_no_date()
    {
        var c = await RegisterAsync();
        var stay = await resort.StayAsync(advance: _ => 700);
        await resort.Do((BookingService s) => s.SetCustomerAsync(stay.Id, c.UserId));
        await resort.Do((AppDbContext db) => db.Set<BookingPayment>().Where(p => p.BookingId == stay.Id).ExecuteDeleteAsync());
        await PayStay(stay.Id);

        var h = await HistoryOf(c);
        var old = Assert.Single(h.Transactions, t => t.AtUtc is null);
        Assert.Equal(700, old.Amount);
        Assert.Equal(h.Invoices[0].GrandTotal, h.TotalPaid);
    }

    [Fact]
    public async Task A_visit_with_the_same_contact_details_only_shows_after_staff_add_it()
    {
        var c = await RegisterAsync("same@example.test", "980-111 2233");
        var room = await resort.AddRoomAsync();
        var (stay, _) = await resort.Do((BookingService s) => s.PlaceAsync(new PlaceBookingCommand
        {
            Source = BookingSource.FrontDesk, Guest = new GuestInput { FullName = "Same Person", Email = "SAME@example.test", Phone = "1234567" },
            CheckIn = resort.Today, CheckOut = resort.Today.AddDays(1), Rooms = [new BookingRoomRequest { RoomId = room, Adults = 1 }],
        }));
        var order = await OrderAsync((await AddTableAsync()).Id, null, "+977 (980) 111-2233");
        var invoice = await PayOrder(order);

        Assert.Empty((await HistoryOf(c)).Transactions);
        Assert.Empty((await HistoryOf(c)).Stays);
        Assert.Null(await resort.AsStaff(c.UserId, (CustomerHistoryService s) => s.GetMyInvoiceAsync(invoice)));
        Assert.Equal([stay, order], (await FileOf(c)).Unlinked.Select(v => v.Id).OrderBy(id => id == order));

        await resort.Do((CustomerHistoryService s) => s.AddToAccountAsync(c.UserId, VisitKind.Stay, stay));
        await resort.Do((CustomerHistoryService s) => s.AddToAccountAsync(c.UserId, VisitKind.Order, order));
        var h = await HistoryOf(c);
        Assert.Equal((stay, order, invoice), (h.Stays.Single().Id, h.Orders.Single().Id, h.Invoices.Single().Id));
        Assert.NotNull(await resort.AsStaff(c.UserId, (CustomerHistoryService s) => s.GetMyInvoiceAsync(invoice)));
        Assert.Empty((await FileOf(c)).Unlinked);

        await resort.Do((CustomerHistoryService s) => s.RemoveFromAccountAsync(c.UserId, VisitKind.Order, order));
        Assert.Empty((await HistoryOf(c)).Invoices);
    }

    [Fact]
    public async Task A_visit_in_another_account_can_not_be_taken_over()
    {
        var (one, other) = (await RegisterAsync(), await RegisterAsync());
        var order = await OrderAsync((await AddTableAsync()).Id, one.UserId);
        await PayOrder(order);

        await Assert.ThrowsAsync<NotFoundException>(() => resort.Do((CustomerHistoryService s) => s.AddToAccountAsync(other.UserId, VisitKind.Order, order)));
        Assert.Empty((await HistoryOf(other)).Orders);
        Assert.Single((await HistoryOf(one)).Orders);
    }

    [Fact]
    public async Task Staff_need_access_to_customer_accounts()
    {
        var c = await RegisterAsync();
        await Assert.ThrowsAsync<DomainException>(() => resort.AsStaff("waiter", (CustomerHistoryService s) => s.GetForStaffAsync(c.UserId)));
        await Assert.ThrowsAsync<DomainException>(() => resort.AsStaff(c.UserId, async (CustomerHistoryService s) =>
        {
            await s.AddToAccountAsync(c.UserId, VisitKind.Order, Guid.NewGuid());
            return true;
        }));
    }

    [Fact]
    public async Task Customers_are_found_by_email_and_by_the_contact_a_guest_gives()
    {
        var c = await RegisterAsync("Find.Me@example.test", "9807654321");
        Assert.Equal(c.UserId, Assert.Single(await resort.Do((ICustomerDirectory d) => d.FindAsync("find.me@EXAMPLE.test"))).UserId);
        Assert.Equal(c.UserId, Assert.Single(await resort.Do((ICustomerDirectory d) => d.FindByContactAsync("other@example.test", "+977 980-7654321"))).UserId);
        Assert.Empty(await resort.Do((ICustomerDirectory d) => d.FindByContactAsync("find.me", "98")));
    }

    [Fact]
    public async Task The_customer_who_reserved_and_arrived_is_offered_for_the_table_until_they_pay()
    {
        var c = await RegisterAsync();
        var table = await AddTableAsync();
        var reservation = await resort.Do(async (AppDbContext db) =>
        {
            var at = DateTime.UtcNow.AddMinutes(5 * 60 + 45); // now in Nepal
            var r = TableReservation.Create("GVT" + c.Code, ContactDetails.WalkIn(), DateOnly.FromDateTime(at), TimeOnly.FromDateTime(at), 3, table, null, c.UserId, at.AddMinutes(-5), true);
            db.Add(r);
            await db.SaveChangesAsync();
            return r.Id;
        });
        Task<string?> Seated() => resort.Do((FoodOrderService s) => s.GetSeatedCustomerAsync(table.Id));

        Assert.Null(await Seated());
        await resort.Do((TableReservationService s) => s.MarkArrivedAsync(reservation));
        Assert.Equal(c.UserId, await Seated());

        var order = await OrderAsync(table.Id, c.UserId);
        await PayOrder(order);
        Assert.Null(await Seated());
        var h = await HistoryOf(c);
        Assert.Equal(3, h.ReservationOf(h.Orders.Single(), utc => utc.AddMinutes(5 * 60 + 45))!.Guests);
    }
}
