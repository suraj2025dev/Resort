using GodValley.Application.Common;
using GodValley.Application.Features.Bookings;
using GodValley.Application.Features.Restaurant;
using GodValley.Application.Features.Rooms;
using GodValley.Domain.Common;
using GodValley.Domain.Restaurant;
using GodValley.Infrastructure.Persistence;

namespace GodValley.Application.Tests;

public class ReservedTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    private DateOnly Tomorrow => resort.Today.AddDays(1);

    [Fact]
    public async Task A_room_is_on_hold_until_staff_confirm_and_then_reserved_for_its_nights()
    {
        var room = await resort.AddRoomAsync();
        var id = (await resort.AsVisitor((BookingService s) => s.PlaceAsync(new PlaceBookingCommand
        {
            Guest = new GuestInput { FullName = "Web Guest", Email = "room@example.test", Phone = "9811112222" },
            CheckIn = Tomorrow, CheckOut = Tomorrow.AddDays(2), Rooms = [new BookingRoomRequest { RoomId = room, Adults = 1 }],
        }))).Id;

        Assert.Equal([HoldState.Free, HoldState.OnHold, HoldState.OnHold, HoldState.Free], await NightsAsync(room));
        Assert.Equal((0, 1, 0), await CountsAsync(room, Tomorrow));
        Assert.Equal("On hold", await OccupancyAsync(room));

        await resort.Do((BookingService s) => s.ConfirmAsync(id));

        Assert.Equal([HoldState.Free, HoldState.Reserved, HoldState.Reserved, HoldState.Free], await NightsAsync(room));
        Assert.Equal((0, 0, 1), await CountsAsync(room, Tomorrow));
        Assert.Equal((1, 0, 0), await CountsAsync(room, Tomorrow.AddDays(2)));
        Assert.Equal("Reserved", await OccupancyAsync(room));

        await resort.Do((BookingService s) => s.CancelAsync(id, "Changed plans", null));

        Assert.All(await NightsAsync(room), s => Assert.Equal(HoldState.Free, s));
        Assert.Equal("Available", await OccupancyAsync(room));
    }

    [Fact]
    public async Task A_table_is_on_hold_until_staff_confirm_and_then_reserved_for_its_time()
    {
        var table = await AddTableAsync(41);
        var id = await ReserveAsync(table, 41, new(18, 0));

        Assert.Equal(HoldState.OnHold, (await SlotAsync(table, 41, new(19, 0))).State);
        await resort.Do((TableReservationService s) => s.ConfirmAsync(id));

        var seen = await SlotAsync(table, 41, new(19, 0));
        Assert.Equal((HoldState.Reserved, null), (seen.State, seen.HeldBy)); // the website doesn't say who
        var staff = (await resort.Do((TableReservationService s) => s.ListSlotAsync(Tomorrow, new(19, 0), 41))).Single(t => t.Table.Id == table);
        Assert.Contains("Table Guest", staff.HeldBy);
        await Assert.ThrowsAsync<DomainException>(() => ReserveAsync(table, 41, new(19, 0)));
        Assert.Equal(HoldState.Free, (await SlotAsync(table, 41, new(20, 0))).State);

        var day = (await resort.Do((TableReservationService s) => s.ListDayAsync(Tomorrow))).Single(t => t.TableId == table);
        Assert.Equal(TableReservationStatus.Confirmed, Assert.Single(day.Reservations).Status);

        await resort.Do((TableReservationService s) => s.CancelAsync(id, "Changed plans"));
        Assert.Equal(HoldState.Free, (await SlotAsync(table, 41, new(19, 0))).State);
    }

    [Fact]
    public async Task Guests_who_arrived_keep_their_table()
    {
        var table = await AddTableAsync(45);
        var id = await ReserveAsync(table, 45, new(18, 0));
        await resort.Do((TableReservationService s) => s.MarkArrivedAsync(id));

        Assert.Equal(HoldState.Reserved, (await SlotAsync(table, 45, new(18, 30))).State);
    }

    private async Task<List<HoldState?>> NightsAsync(Guid room)
    {
        var card = (await resort.Do((RoomService s) => s.ListOffersAsync())).Single(c => c.Matches(room));
        return (await resort.AsVisitor((AvailabilityService s) => s.NightsAsync([card], resort.Today, 4)))[card.Id].Select(n => n.State).ToList();
    }

    private async Task<(int Free, int OnHold, int Reserved)> CountsAsync(Guid room, DateOnly night)
    {
        var a = (await resort.AsVisitor((AvailabilityService s) => s.SearchAsync(night, night.AddDays(1), online: true))).Single(a => a.Room.Matches(room));
        return (a.FreeRooms, a.OnHoldRooms, a.ReservedRooms);
    }

    private async Task<string> OccupancyAsync(Guid room) =>
        (await resort.Do((RoomService s) => s.ListUnitsAsync(null, null))).Single(u => u.UnitId == room).Occupancy;

    private async Task<TableSlotDto> SlotAsync(Guid table, int guests, TimeOnly time) =>
        (await resort.AsVisitor((TableReservationService s) => s.ListSlotAsync(Tomorrow, time, guests, online: true))).Single(t => t.Table.Id == table);

    private async Task<Guid> ReserveAsync(Guid table, int guests, TimeOnly time) =>
        (await resort.AsVisitor((TableReservationService s) => s.CreateAsync(new TableReservationCommand
        {
            Guest = new GuestInput { FullName = "Table Guest", Email = "table@example.test", Phone = "9833334444" },
            Date = Tomorrow, Time = time, Guests = guests, TableId = table,
        }))).Id;

    private Task<Guid> AddTableAsync(int capacity) => resort.Do(async (AppDbContext db) =>
    {
        var table = new DiningTable($"Table {capacity}", $"T{capacity}", capacity);
        db.Add(table);
        await db.SaveChangesAsync();
        return table.Id;
    });
}
