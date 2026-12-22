using GodValley.Application.Features.Bookings;
using GodValley.Application.Features.Packages;
using GodValley.Application.Features.Rooms;
using GodValley.Domain.Packages;
using Xunit;

namespace GodValley.Application.Tests;

public class PackageRoomsTests
{
    private static readonly Guid Deluxe = Guid.NewGuid();

    private static RoomAvailabilityDto Card(Guid type, int free, decimal rate)
    {
        var id = Guid.NewGuid();
        return new RoomAvailabilityDto(new RoomCardDto(id, type, "C", "Room", null, null, rate, 2, 1, null, null, [], [], [id], false), free);
    }

    private static List<PackageLineInput> Includes(Guid type, int quantity) =>
        [new() { Kind = PackageItemKind.Room, SourceId = type, Title = "Room", Quantity = quantity, Unit = PackagePriceUnit.PerNight }];

    [Fact]
    public void Adds_included_rooms_and_spreads_over_cards_of_the_same_type()
    {
        RoomAvailabilityDto[] cards = [Card(Deluxe, 1, 5_000), Card(Deluxe, 3, 9_000)];
        var lines = new List<BookingRoomRequest>();
        PackageRooms.Fit(lines, cards, Includes(Deluxe, 2), adults: 4, children: 1);
        Assert.Equal([1, 1], lines.Select(l => l.Quantity));
        Assert.Equal(4, lines.Sum(l => l.Adults));
        Assert.Equal(1, lines.Sum(l => l.Children));
    }

    [Fact]
    public void Takes_back_only_the_rooms_it_added()
    {
        RoomAvailabilityDto[] cards = [Card(Deluxe, 5, 5_000)];
        var lines = new List<BookingRoomRequest> { new() { RoomId = cards[0].Room.Id, Quantity = 1, Adults = 2 } };
        PackageRooms.Fit(lines, cards, Includes(Deluxe, 3), 6, 0);
        Assert.Equal(3, lines[0].Quantity);
        PackageRooms.Fit(lines, cards, null, 6, 0);
        Assert.Equal(1, Assert.Single(lines).Quantity);
        Assert.Equal(2, lines[0].Adults);
    }

    [Fact]
    public void Leaves_a_matching_choice_alone()
    {
        RoomAvailabilityDto[] cards = [Card(Deluxe, 5, 5_000)];
        var lines = new List<BookingRoomRequest> { new() { RoomId = cards[0].Room.Id, Quantity = 1, Adults = 1 } };
        PackageRooms.Fit(lines, cards, Includes(Deluxe, 1), 2, 0);
        Assert.Equal(1, Assert.Single(lines).Adults);
        Assert.Equal(0, lines[0].FromPackage);
    }
}
