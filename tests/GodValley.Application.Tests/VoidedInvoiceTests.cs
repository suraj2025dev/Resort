using GodValley.Application.Features.Billing;
using GodValley.Application.Features.Bookings;
using GodValley.Application.Features.Restaurant;
using GodValley.Domain.Audit;
using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Restaurant;
using GodValley.Infrastructure.Persistence;
using GodValley.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Tests;

public class VoidedInvoiceTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    private static int tables;

    private Task<Guid> PayStay(Guid id) => resort.Do((BillingService s) => s.PayResortAsync(new PaymentCommand { SourceId = id, Method = PaymentMethod.Card }));
    private Task<Guid> PayOrder(Guid id) => resort.Do((BillingService s) => s.PayRestaurantAsync(new PaymentCommand { SourceId = id, Method = PaymentMethod.Card }));
    private Task Void(Guid invoiceId) => resort.Do((BillingService s) => s.VoidAsync(invoiceId, "Wrong name"));
    private async Task<FoodOrderRowDto> Order(Guid id) => (await resort.Do((FoodOrderService s) => s.GetAsync(id)))!;

    private async Task<Guid> AddTable()
    {
        var n = Interlocked.Increment(ref tables);
        return await resort.Do(async (AppDbContext db) =>
        {
            var t = new DiningTable($"Void table {n}", $"VT{n}", 4);
            db.Add(t);
            await db.SaveChangesAsync();
            return t.Id;
        });
    }

    private async Task<Guid> OrderAtTable(Guid table, int quantity = 1)
    {
        var id = await resort.Do((FoodOrderService s) => s.OrderForTableAsync(table, null, null, null, [new OrderItemRequest(resort.DishId, quantity)]));
        await resort.Do((FoodOrderService s) => s.ServeAllAsync(id));
        return id;
    }

    [Fact]
    public async Task A_restaurant_order_can_be_corrected_and_billed_again_after_its_invoice_is_voided()
    {
        var order = await OrderAtTable(await AddTable());
        await Void(await PayOrder(order));

        var open = await Order(order);
        Assert.Equal(FoodOrderStatus.Open, open.Status);
        Assert.All(open.Items, i => Assert.Equal(FoodItemStatus.Served, i.Status));

        await resort.Do((FoodOrderService s) => s.AddItemsAsync(order, [new OrderItemRequest(resort.DishId, 2)]));
        await resort.Do((FoodOrderService s) => s.ServeAllAsync(order));
        await PayOrder(order);

        Assert.Equal(1200, Assert.Single(await resort.PaidInvoicesAsync(order)).Subtotal);
        Assert.Equal(FoodOrderStatus.Paid, (await Order(order)).Status);
    }

    [Fact]
    public async Task New_guests_at_the_table_do_not_get_the_reopened_order()
    {
        var table = await AddTable();
        var old = await OrderAtTable(table);
        await Void(await PayOrder(old));

        Assert.Null(await resort.Do((FoodOrderService s) => s.GetOpenForTableAsync(table)));
        var tile = (await resort.Do((MenuService s) => s.ListTableStatesAsync())).Single(t => t.Id == table);
        Assert.Equal(TableState.Open, tile.State);
        var next = await OrderAtTable(table);

        Assert.NotEqual(old, next);
        Assert.Single((await Order(old)).Items);
    }

    [Fact]
    public async Task A_guest_cannot_leave_with_a_reopened_room_service_order()
    {
        var stay = await resort.StayAsync();
        var order = await resort.RoomServiceAsync(stay);
        var own = await PayOrder(order); // paid by itself, not with the room
        await PayStay(stay.Id);
        await Void(own);

        await Assert.ThrowsAsync<DomainException>(() => resort.Do((FoodOrderService s) => s.ChargeToRoomAsync(order)));
        await Assert.ThrowsAsync<DomainException>(() => resort.Do((BookingService s) => s.CheckOutAsync(stay.Id)));

        await PayOrder(order);
        await resort.Do((BookingService s) => s.CheckOutAsync(stay.Id));
    }

    /// <summary>What voiding did before it reopened the bill: only the invoice changed.</summary>
    private Task VoidTheOldWay(Guid invoiceId) => resort.Do(async (AppDbContext db) =>
    {
        (await db.Invoices.SingleAsync(i => i.Id == invoiceId)).Void("Wrong name");
        await db.SaveChangesAsync();
    });

    private Task RunCorrection() => resort.Do(async (AppDbContext db) =>
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync(BookingHoldsAndVoidedBills.CorrectVoidedStays);
        await tx.CommitAsync();
    });

    [Fact]
    public async Task Stays_voided_before_the_fix_are_corrected()
    {
        var stay = await resort.StayAsync(advance: _ => 1000);
        await resort.RoomServiceAsync(stay);
        var first = await PayStay(stay.Id);
        await VoidTheOldWay(first);
        Assert.Equal(0, (await resort.BookingAsync(stay.Id)).BalanceDue); // the old mistake

        // Billed again for nothing and voided again, then a real advance.
        var twice = await resort.StayAsync();
        await VoidTheOldWay(await PayStay(twice.Id));
        await VoidTheOldWay(await PayStay(twice.Id));
        await resort.Do((BookingService s) => s.RecordPaymentAsync(twice.Id, 700, PaymentMethod.Cash));

        var settled = await resort.StayAsync(advance: _ => 1000);
        await PayStay(settled.Id);
        var voidedNow = await resort.StayAsync(advance: _ => 1000);
        await Void(await PayStay(voidedNow.Id));

        for (var run = 0; run < 2; run++)
        {
            await RunCorrection();
            var fixedStay = await resort.BookingAsync(stay.Id);
            Assert.Equal((1000m, PaymentStatus.Partial), (fixedStay.AmountPaid, fixedStay.PaymentStatus));
            Assert.Equal(700, (await resort.BookingAsync(twice.Id)).AmountPaid);
            Assert.Equal(0, (await resort.BookingAsync(settled.Id)).BalanceDue);
            Assert.Equal(1000, (await resort.BookingAsync(voidedNow.Id)).AmountPaid);
        }

        Assert.Equal(1, await resort.Do((AppDbContext db) => db.Set<ActivityLogEntry>().CountAsync(a => a.SubjectId == stay.Id && a.Details!.Contains("corrected"))));
        await PayStay(stay.Id);
        var before = (await resort.Do((BillingService s) => s.GetAsync(first)))!;
        var again = Assert.Single(await resort.PaidInvoicesAsync(stay.Id));
        Assert.Equal((before.GrandTotal, before.AmountDue), (again.GrandTotal, again.AmountDue));
    }
}
