using GodValley.Application.Features.Bookings;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Tests;

public class OnlineBookingTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    private static int guests;

    private async Task<Guid> BookOnline(Guid roomId, string? email = null, string? phone = null, string? address = null, int nights = 1, int rooms = 1)
    {
        var n = Interlocked.Increment(ref guests);
        return (await resort.AsVisitor((BookingService s) => s.PlaceAsync(new PlaceBookingCommand
        {
            Guest = new GuestInput { FullName = "Web Guest", Email = email ?? $"web{n}@example.test", Phone = phone ?? $"98{n:D8}" },
            VisitorAddress = address, CheckIn = resort.Today.AddDays(1), CheckOut = resort.Today.AddDays(1 + nights),
            Rooms = [new BookingRoomRequest { RoomId = roomId, Quantity = rooms, Adults = rooms }],
        }))).Id;
    }

    /// <summary>Lets the time to confirm run out, then runs the background job.</summary>
    private async Task ReleaseLater(Guid id)
    {
        await resort.Do((AppDbContext db) => db.Bookings.Where(b => b.Id == id && b.HoldUntilUtc != null)
            .ExecuteUpdateAsync(b => b.SetProperty(x => x.HoldUntilUtc, DateTime.UtcNow.AddMinutes(-1))));
        await resort.AsVisitor((BookingService s) => s.ReleaseExpiredAsync());
    }

    [Fact]
    public async Task Rooms_of_an_unconfirmed_online_booking_are_released()
    {
        var room = await resort.AddRoomAsync();
        var id = await BookOnline(room);
        await resort.AsVisitor((BookingService s) => s.ReleaseExpiredAsync());
        Assert.Equal(BookingStatus.Pending, (await resort.BookingAsync(id)).Status); // still in time
        await Assert.ThrowsAsync<DomainException>(() => BookOnline(room));

        await ReleaseLater(id);

        var released = await resort.BookingAsync(id);
        Assert.Equal((BookingStatus.Cancelled, "Not confirmed in time"), (released.Status, released.CancellationReason));
        await BookOnline(room);
    }

    [Fact]
    public async Task Confirmed_or_paid_or_staff_bookings_are_kept()
    {
        var confirmed = await BookOnline(await resort.AddRoomAsync());
        await resort.Do((BookingService s) => s.ConfirmAsync(confirmed));
        var paid = await BookOnline(await resort.AddRoomAsync());
        await resort.Do((BookingService s) => s.RecordPaymentAsync(paid, 500, PaymentMethod.Cash));
        var staff = await resort.BookAsync(await resort.AddRoomAsync(), resort.Today, resort.Today.AddDays(1));

        foreach (var id in new[] { confirmed, paid, staff }) await ReleaseLater(id);

        Assert.Equal(BookingStatus.Confirmed, (await resort.BookingAsync(confirmed)).Status);
        Assert.Equal(BookingStatus.Pending, (await resort.BookingAsync(paid)).Status);
        Assert.Equal(BookingStatus.Confirmed, (await resort.BookingAsync(staff)).Status);
        Assert.Null((await resort.BookingAsync(staff)).HoldUntilUtc);
    }

    [Fact]
    public async Task One_guest_can_only_have_a_few_bookings_waiting()
    {
        await BookOnline(await resort.AddRoomAsync(), email: "prank@example.test");
        await BookOnline(await resort.AddRoomAsync(), email: "PRANK@example.test", phone: "+977 9811111111");
        var third = await BookOnline(await resort.AddRoomAsync(), email: "prank@example.test");
        var room = await resort.AddRoomAsync();

        await Assert.ThrowsAsync<DomainException>(() => BookOnline(room, email: "prank@example.test"));
        await BookOnline(room); // someone else

        await resort.Do((BookingService s) => s.ConfirmAsync(third));
        await BookOnline(await resort.AddRoomAsync(), email: "prank@example.test");
        // The same phone number written another way counts too: one booking so far.
        await BookOnline(await resort.AddRoomAsync(), phone: "9811111111");
        await BookOnline(await resort.AddRoomAsync(), phone: "981-1111111");
        await Assert.ThrowsAsync<DomainException>(async () => await BookOnline(await resort.AddRoomAsync(), phone: "9811111111"));
    }

    [Fact]
    public async Task One_network_address_can_only_make_a_few_bookings_a_day()
    {
        for (var i = 0; i < OnlineBookingLimits.PerAddress; i++) await BookOnline(await resort.AddRoomAsync(), address: "203.0.113.7");
        var room = await resort.AddRoomAsync();

        await Assert.ThrowsAsync<DomainException>(() => BookOnline(room, address: "203.0.113.7"));
        await BookOnline(room, address: "203.0.113.8");
    }

    [Fact]
    public async Task One_online_booking_cannot_take_the_whole_resort()
    {
        var room = await resort.AddRoomAsync();

        var nights = await Assert.ThrowsAsync<DomainException>(() => BookOnline(room, nights: OnlineBookingLimits.Nights + 1));
        var rooms = await Assert.ThrowsAsync<DomainException>(() => BookOnline(room, rooms: OnlineBookingLimits.Rooms + 1));

        Assert.Contains("nights can be booked online", nights.Message);
        Assert.Contains("rooms can be booked online", rooms.Message);
        await resort.BookAsync(room, resort.Today, resort.Today.AddDays(60)); // staff can
    }
}
