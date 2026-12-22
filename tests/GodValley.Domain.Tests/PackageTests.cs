using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Packages;
using GodValley.Domain.Rooms;
using Xunit;

namespace GodValley.Domain.Tests;

public class PackageTests
{
    private static readonly DateOnly Today = new(2026, 12, 18);
    private readonly Room _deluxe = new("DLX", "Deluxe Room");
    private readonly Guid _breakfast = Guid.NewGuid();

    public PackageTests()
    {
        _deluxe.AddUnit("101", null, null, new RoomDetails(6_000m, 2, 1));
        _deluxe.AddUnit("102", null, null, new RoomDetails(6_000m, 2, 1));
    }

    private PackageLineData RoomLine(decimal price, int quantity = 1) =>
        new(null, PackageItemKind.Room, _deluxe.Id, "Deluxe Room", quantity, price, PackagePriceUnit.PerNight);

    private PackageLineData Breakfast(decimal price) =>
        new(null, PackageItemKind.Service, _breakfast, "Breakfast", 1, price, PackagePriceUnit.PerGuestPerNight);

    private Package TwoNights(params PackageLineData[] items)
    {
        var p = new Package("P", "Winter", 1_000m, durationDays: 3, durationNights: 2);
        p.SetItems(items, pricedForGuests: 2);
        return p;
    }

    private Booking BookingWithRooms(int rooms, int nights = 2)
    {
        var b = Booking.Create("GVR1", BookingSource.FrontDesk, ContactDetails.Create("Guest", null, "1"),
            StayPeriod.Create(Today, Today.AddDays(nights)), new TaxPolicy(0, 0), null, null, Today);
        b.AddRoom(_deluxe, rooms, 2 * rooms, 0, _deluxe.Units.Take(rooms).ToList());
        return b;
    }

    [Fact]
    public void Advertised_price_adds_up_the_package_prices_per_person()
    {
        // Room 4,000 x 2 nights + breakfast 300 x 2 guests x 2 nights + 1,000 x 2 guests = 11,200 for two.
        Assert.Equal(5_600m, TwoNights(RoomLine(4_000m), Breakfast(300m)).PricePerPerson);
    }

    [Fact]
    public void Package_without_items_keeps_its_rate_per_person() => Assert.Equal(1_000m, TwoNights().PricePerPerson);

    [Fact]
    public void Package_needs_a_price()
    {
        var p = new Package("P", "Free", 0, 2, 1);
        Assert.Throws<DomainException>(() => p.SetItems([RoomLine(0)], 2));
    }

    [Fact]
    public void Room_in_a_package_cannot_be_priced_once() =>
        Assert.Throws<DomainException>(() => TwoNights(RoomLine(4_000m) with { Unit = PackagePriceUnit.Once }));

    [Fact]
    public void Included_room_is_charged_at_the_package_price_only()
    {
        var b = BookingWithRooms(1);
        b.SetPackage(TwoNights(RoomLine(4_000m), Breakfast(300m)), b.TotalGuests);
        Assert.Equal(0, b.RoomsTotal);
        Assert.Equal(11_200m, b.GrandTotal);
    }

    [Fact]
    public void Rooms_beyond_the_package_are_charged_at_their_own_rate()
    {
        var b = BookingWithRooms(2);
        b.SetPackage(TwoNights(RoomLine(4_000m)), b.TotalGuests);
        Assert.Equal(6_000m * 2, b.RoomsTotal);
    }

    [Fact]
    public void Package_added_before_the_room_still_covers_it()
    {
        var b = Booking.Create("GVR2", BookingSource.Online, ContactDetails.Create("Guest", null, "1"),
            StayPeriod.Create(Today, Today.AddDays(2)), new TaxPolicy(0, 0), null, null, Today);
        b.SetPackage(TwoNights(RoomLine(4_000m)), 2);
        Assert.Equal(1, Assert.Single(b.MissingPackageRooms()).Count);
        b.AddRoom(_deluxe, 1, 2, 0, _deluxe.Units.Take(1).ToList());
        Assert.Empty(b.MissingPackageRooms());
        Assert.Equal(0, b.RoomsTotal);
    }

    [Fact]
    public void Longer_stay_pays_the_nightly_package_prices_for_every_night()
    {
        var b = BookingWithRooms(1, nights: 5);
        b.SetPackage(TwoNights(RoomLine(4_000m)), 2);
        Assert.Equal(4_000m * 5 + 2_000m, b.PackageTotal);
    }

    [Fact]
    public void Changing_a_guests_package_leaves_the_catalogue_alone_and_reopens_the_payment()
    {
        var package = TwoNights(RoomLine(4_000m));
        var b = BookingWithRooms(1);
        b.SetPackage(package, 2);
        b.RecordPayment(b.GrandTotal, PaymentMethod.Cash);
        Assert.Equal(PaymentStatus.Paid, b.PaymentStatus);

        b.CustomisePackage(package.Id, "Winter for the Rais", 1_000m, 2, [RoomLine(3_500m), Breakfast(900m)]);

        Assert.Equal(3_500m * 2 + 900m * 4 + 2_000m, b.PackageTotal);
        Assert.Equal(PaymentStatus.Partial, b.PaymentStatus);
        Assert.Equal(4_000m, Assert.Single(package.Items).Price);
    }

    [Fact]
    public void Editing_keeps_lines_that_are_only_changed()
    {
        var p = TwoNights(RoomLine(4_000m), Breakfast(300m));
        var room = p.Items.First(i => i.Kind == PackageItemKind.Room);
        p.SetItems([RoomLine(4_500m) with { Id = room.Id }], 2);
        Assert.Same(room, Assert.Single(p.Items));
        Assert.Equal(4_500m, room.Price);
    }

    [Fact]
    public void Taking_the_package_off_charges_the_room_again()
    {
        var b = BookingWithRooms(1);
        b.SetPackage(TwoNights(RoomLine(4_000m)), 2);
        b.SetPackage(null, 0);
        Assert.Equal(12_000m, b.GrandTotal);
    }

    [Fact]
    public void Package_cannot_change_after_check_out()
    {
        var b = BookingWithRooms(1);
        b.CheckIn(DateTime.UtcNow);
        b.CustomisePackage(null, "Extras", 0, 2, [Breakfast(300m)]);
        b.RecordPayment(b.GrandTotal, PaymentMethod.Cash);
        b.CheckOut(DateTime.UtcNow);
        Assert.Throws<DomainException>(() => b.CustomisePackage(null, "Extras", 0, 2, [Breakfast(100m)]));
    }
}
