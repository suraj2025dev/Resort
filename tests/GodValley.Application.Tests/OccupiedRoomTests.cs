using GodValley.Application.Features.Bookings;
using GodValley.Domain.Common;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Tests;

public class OccupiedRoomTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    [Fact]
    public async Task A_guest_past_the_check_out_date_keeps_the_room_for_today()
    {
        var today = resort.Today;
        var (stay, room) = await StayUntilAsync(today.AddDays(-1));

        await Assert.ThrowsAsync<DomainException>(() => resort.BookAsync(room, today, today.AddDays(1)));
        // Only today is held; the days after can still be sold.
        await resort.BookAsync(room, today.AddDays(1), today.AddDays(2));
        Assert.NotEqual(Guid.Empty, stay);
    }

    [Fact]
    public async Task Nobody_can_be_checked_in_to_an_occupied_room()
    {
        var today = resort.Today;
        // Due out today, so the room can be booked for tonight, but the guest is still in it.
        var (_, room) = await StayUntilAsync(today);
        var next = await resort.BookAsync(room, today, today.AddDays(1));

        var ex = await Assert.ThrowsAsync<DomainException>(() => resort.Do((BookingService s) => s.CheckInAsync(next)));

        Assert.Contains("still occupied", ex.Message);
    }

    /// <summary>A checked-in guest who arrived two days ago.</summary>
    private async Task<(Guid Booking, Guid Room)> StayUntilAsync(DateOnly checkOut)
    {
        var stay = await resort.StayAsync();
        var arrived = resort.Today.AddDays(-2);
        await resort.Do((AppDbContext db) => db.Database.ExecuteSqlAsync(
            $"""UPDATE "Bookings" SET "CheckIn" = {arrived}, "CheckOut" = {checkOut} WHERE "Id" = {stay.Id}"""));
        return (stay.Id, stay.RoomUnitIds[0]);
    }
}
