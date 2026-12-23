using GodValley.Application.Features.Bookings;
using GodValley.Application.Features.Rooms;
using Xunit;

namespace GodValley.Application.Tests;

public class GuestRoomsTests
{
    // Every room holds 2 adults and 1 child.
    private static RoomAvailabilityDto Card()
    {
        var id = Guid.NewGuid();
        return new RoomAvailabilityDto(new RoomCardDto(id, Guid.NewGuid(), "C", "Room", null, null, 5_000, 2, 1, null, null, [], [], [id], false), 5);
    }

    private static BookingRoomRequest Line(RoomAvailabilityDto card, int quantity = 1, int adults = 1, int children = 0) =>
        new() { RoomId = card.Room.Id, Quantity = quantity, Adults = adults, Children = children };

    [Fact]
    public void Shares_the_party_out_over_the_rooms()
    {
        RoomAvailabilityDto[] cards = [Card(), Card()];
        BookingRoomRequest[] lines = [Line(cards[0]), Line(cards[1])];
        Assert.Equal((4, 2), GuestRooms.Fit(lines, cards, 4, 2));
        Assert.Equal([(2, 1), (2, 1)], lines.Select(l => (l.Adults, l.Children)));
        Assert.Null(GuestRooms.Problem(lines, 4, 2));
    }

    [Fact]
    public void Two_guests_get_one_room_each()
    {
        RoomAvailabilityDto[] cards = [Card(), Card()];
        BookingRoomRequest[] lines = [Line(cards[0], adults: 2), Line(cards[1])];
        Assert.Equal((2, 0), GuestRooms.Fit(lines, cards, 2, 0));
        Assert.Equal([1, 1], lines.Select(l => l.Adults));
    }

    [Fact]
    public void Says_how_many_guests_have_no_room()
    {
        RoomAvailabilityDto[] cards = [Card()];
        BookingRoomRequest[] lines = [Line(cards[0])];
        Assert.Equal((5, 0), GuestRooms.Fit(lines, cards, 5, 0));
        Assert.Equal(2, lines[0].Adults);
        Assert.StartsWith("3 of 5 guests still need a room", GuestRooms.Problem(lines, 5, 0));
        lines[0].Quantity = 3;
        GuestRooms.Fit(lines, cards, 5, 0);
        Assert.Equal(5, lines[0].Adults);
        Assert.Null(GuestRooms.Problem(lines, 5, 0));
    }

    [Fact]
    public void Leaves_guests_moved_by_hand_and_grows_with_more_rooms_than_adults()
    {
        RoomAvailabilityDto[] cards = [Card(), Card()];
        BookingRoomRequest[] lines = [Line(cards[0], adults: 1), Line(cards[1], adults: 2)];
        GuestRooms.Fit(lines, cards, 3, 0);
        Assert.Equal([1, 2], lines.Select(l => l.Adults));
        Assert.Equal((2, 0), GuestRooms.Fit(lines, cards, 1, 0));
    }
}
