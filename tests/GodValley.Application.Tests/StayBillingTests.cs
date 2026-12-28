using GodValley.Application.Features.Billing;
using GodValley.Application.Features.Bookings;
using GodValley.Application.Features.Restaurant;
using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Settings;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Tests;

public class StayBillingTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    private Task<Guid> Pay(Guid bookingId) =>
        resort.Do((BillingService s) => s.PayResortAsync(new PaymentCommand { SourceId = bookingId, Method = PaymentMethod.Card }));

    private Task<Guid> PayOrder(Guid orderId) =>
        resort.Do((BillingService s) => s.PayRestaurantAsync(new PaymentCommand { SourceId = orderId, Method = PaymentMethod.Card }));

    private Task CheckOut(Guid bookingId) => resort.Do((BookingService s) => s.CheckOutAsync(bookingId));

    [Fact]
    public async Task A_prepaid_guest_cannot_check_out_without_the_final_bill()
    {
        var stay = await resort.StayAsync(advance: b => b.GrandTotal);
        await resort.RoomServiceAsync(stay);

        await Assert.ThrowsAsync<DomainException>(() => CheckOut(stay.Id));

        await Pay(stay.Id);
        var invoice = Assert.Single(await resort.PaidInvoicesAsync(stay.Id));
        Assert.True(invoice.AmountDue > 0); // the food
        await CheckOut(stay.Id);
        Assert.Equal(BookingStatus.CheckedOut, (await resort.BookingAsync(stay.Id)).Status);
    }

    [Fact]
    public async Task Nothing_can_be_ordered_to_the_room_after_the_final_bill()
    {
        var stay = await resort.StayAsync();
        await Pay(stay.Id);

        var ex = await Assert.ThrowsAsync<DomainException>(() => resort.RoomServiceAsync(stay));

        Assert.Contains("final bill", ex.Message);
        Assert.Empty(await resort.Do((FoodOrderService s) => s.ListForBookingAsync(stay.Id)));
    }

    [Fact]
    public async Task Two_payments_at_the_same_moment_make_one_invoice()
    {
        for (var i = 0; i < 5; i++)
        {
            var stay = await resort.StayAsync();
            await PayTwice(() => Pay(stay.Id));
            Assert.Single(await resort.PaidInvoicesAsync(stay.Id));

            var table = await resort.Do(async (AppDbContext db) =>
            {
                var t = new DiningTable($"Table {i}", $"TB{i}", 4);
                db.Add(t);
                await db.SaveChangesAsync();
                return t.Id;
            });
            var order = await resort.Do((FoodOrderService s) => s.OrderForTableAsync(table, null, null, null, [new OrderItemRequest(resort.DishId, 1)]));
            await resort.Do((FoodOrderService s) => s.ServeAllAsync(order));
            await PayTwice(() => PayOrder(order));
            Assert.Single(await resort.PaidInvoicesAsync(order));
        }
    }

    private static async Task PayTwice(Func<Task<Guid>> pay)
    {
        var errors = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Record.ExceptionAsync(pay)));
        Assert.IsType<DomainException>(Assert.Single(errors, e => e is not null));
    }

    [Fact]
    public async Task A_voided_final_bill_can_be_made_again_with_the_same_amounts()
    {
        var stay = await resort.StayAsync(advance: _ => 1000);
        await resort.RoomServiceAsync(stay);
        var first = await Pay(stay.Id);
        await resort.Do((BillingService s) => s.VoidAsync(first, "Wrong name"));

        await Assert.ThrowsAsync<DomainException>(() => CheckOut(stay.Id));
        await Pay(stay.Id);

        var before = (await resort.Do((BillingService s) => s.GetAsync(first)))!;
        var again = Assert.Single(await resort.PaidInvoicesAsync(stay.Id));
        Assert.Equal((before.GrandTotal, 1000m, before.AmountDue), (again.GrandTotal, again.AdvancePaid, again.AmountDue));
        await CheckOut(stay.Id);
    }

    [Fact]
    public async Task Voiding_one_of_two_invoices_for_a_stay_leaves_it_settled()
    {
        // Two payments at the same moment could leave this behind before they were locked.
        var stay = await resort.StayAsync();
        await Pay(stay.Id);
        var duplicate = await resort.Do(async (AppDbContext db) =>
        {
            var i = Invoice.Draft("INV-COPY", InvoiceKind.Resort, stay.Code, stay.Guest, TaxPolicy.NepalDefault, bookingId: stay.Id);
            i.AddLine("Resort", "Room", 1, 3000);
            i.Pay(PaymentMethod.Card, 0, "Admin", DateTime.UtcNow);
            db.Add(i);
            await db.SaveChangesAsync();
            return i.Id;
        });

        await resort.Do((BillingService s) => s.VoidAsync(duplicate, "Billed twice"));

        Assert.Equal(0, (await resort.BookingAsync(stay.Id)).BalanceDue);
        await CheckOut(stay.Id);
    }

    [Fact]
    public async Task The_final_bill_uses_the_tax_rates_of_the_booking()
    {
        var stay = await resort.StayAsync();
        async Task SetVat(decimal rate) => await resort.Do((AppDbContext db) => db.Set<ResortProfile>().ExecuteUpdateAsync(s => s.SetProperty(p => p.VatRate, rate)));
        await SetVat(0.15m);
        try
        {
            var bill = await resort.Do((BillingService s) => s.PreviewResortAsync(new PaymentCommand { SourceId = stay.Id }));
            Assert.Equal((0.13m, stay.GrandTotal), (bill.VatRate, bill.GrandTotal));
        }
        finally { await SetVat(0.13m); }
    }
}
