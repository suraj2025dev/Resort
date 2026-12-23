using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Rooms;
using GodValley.Domain.Staff;

namespace GodValley.Domain.Tests;

public class TaxPolicyTests
{
    [Fact]
    public void Service_charge_then_vat_on_top()
    {
        var p = TaxPolicy.NepalDefault.Calculate(10_000m);
        Assert.Equal(1_000m, p.ServiceCharge);
        Assert.Equal(1_430m, p.Vat);
        Assert.Equal(12_430m, p.GrandTotal);
    }

    [Fact]
    public void Discount_applies_before_tax()
    {
        var p = TaxPolicy.NepalDefault.Calculate(10_000m, discountPercent: 10);
        Assert.Equal(1_000m, p.Discount);
        Assert.Equal(900m, p.ServiceCharge);
        Assert.Equal(1_287m, p.Vat);
        Assert.Equal(11_187m, p.GrandTotal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Discount_out_of_range_is_rejected(decimal percent) =>
        Assert.Throws<DomainException>(() => TaxPolicy.NepalDefault.Calculate(100m, percent));
}

public class StayPeriodTests
{
    [Fact]
    public void Check_out_must_follow_check_in() =>
        Assert.Throws<DomainException>(() => StayPeriod.Create(new DateOnly(2026, 1, 2), new DateOnly(2026, 1, 2)));

    [Fact]
    public void Longer_than_sixty_nights_is_rejected() =>
        Assert.Throws<DomainException>(() => StayPeriod.Create(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 15)));
}

public class BookingTests
{
    private static readonly DateOnly Today = new(2026, 12, 18);

    private static (Booking Booking, Room Room) NewBooking(BookingSource source = BookingSource.Online)
    {
        var room = new Room("STD", "Standard Room");
        var unit = room.AddUnit("S101", null, null, new RoomDetails(3_000m, 2, 1));
        var booking = Booking.Create("GVR000001", source, ContactDetails.Create("Test Guest", "guest@example.com", "9800000000"),
            StayPeriod.Create(Today, Today.AddDays(2)), TaxPolicy.NepalDefault, null, null, Today);
        booking.AddRoom(room, 1, 2, 0, [unit]);
        return (booking, room);
    }

    [Fact]
    public void Online_bookings_start_pending_and_front_desk_bookings_confirmed()
    {
        Assert.Equal(BookingStatus.Pending, NewBooking().Booking.Status);
        Assert.Equal(BookingStatus.Confirmed, NewBooking(BookingSource.FrontDesk).Booking.Status);
    }

    [Fact]
    public void Total_includes_nights_service_charge_and_vat()
    {
        var (booking, _) = NewBooking();
        Assert.Equal(2, booking.Nights);
        Assert.Equal(7_458m, booking.GrandTotal); // 3,000 x 2 nights + 10% SC + 13% VAT
        Assert.Equal(7_458m, booking.BalanceDue);
    }

    [Fact]
    public void Past_check_in_is_rejected() =>
        Assert.Throws<DomainException>(() => Booking.Create("X", BookingSource.Online, ContactDetails.Create("A", null, "1"),
            StayPeriod.Create(Today.AddDays(-1), Today.AddDays(1)), TaxPolicy.NepalDefault, null, null, Today));

    [Fact]
    public void Too_many_guests_for_the_room_is_rejected()
    {
        var room = new Room("STD", "Standard Room");
        var unit = room.AddUnit("S101", null, null, new RoomDetails(3_000m, 2, 1));
        var booking = Booking.Create("X", BookingSource.Online, ContactDetails.Create("A", null, "1"),
            StayPeriod.Create(Today, Today.AddDays(1)), TaxPolicy.NepalDefault, null, null, Today);
        Assert.Throws<DomainException>(() => booking.AddRoom(room, 1, 3, 0, [unit]));
    }

    [Fact]
    public void Cannot_check_out_with_a_balance_due()
    {
        var (booking, _) = NewBooking();
        booking.CheckIn(DateTime.UtcNow);
        Assert.Throws<DomainException>(() => booking.CheckOut(DateTime.UtcNow));
        booking.RecordPayment(booking.BalanceDue, PaymentMethod.Cash);
        booking.CheckOut(DateTime.UtcNow);
        Assert.Equal(BookingStatus.CheckedOut, booking.Status);
    }

    [Fact]
    public void Check_in_records_the_guests_who_arrived()
    {
        var (booking, _) = NewBooking();
        booking.CheckIn(DateTime.UtcNow, 1, 1);
        Assert.Equal(1, booking.ArrivedAdults);
        Assert.Equal(1, booking.ArrivedChildren);
        Assert.Equal(BookingStatus.CheckedIn, booking.Status);
    }

    [Fact]
    public void Check_in_needs_at_least_one_adult()
    {
        var (booking, _) = NewBooking();
        Assert.Throws<DomainException>(() => booking.CheckIn(DateTime.UtcNow, 0, 2));
    }

    [Fact]
    public void Checked_in_booking_cannot_be_cancelled()
    {
        var (booking, _) = NewBooking();
        booking.CheckIn(DateTime.UtcNow);
        Assert.Throws<DomainException>(() => booking.Cancel("Guest request", null, DateTime.UtcNow));
    }

    [Fact]
    public void Cancelled_booking_takes_no_payment()
    {
        var (booking, _) = NewBooking();
        booking.Cancel("Guest request", null, DateTime.UtcNow);
        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.Throws<DomainException>(() => booking.RecordPayment(100m, PaymentMethod.Cash));
    }
}

public class InvoiceTests
{
    private static Invoice Draft()
    {
        var inv = Invoice.Draft("INV000001", InvoiceKind.Restaurant, "GVO000001", ContactDetails.Create("Walk-in", null, null), TaxPolicy.NepalDefault);
        inv.AddLine("Restaurant", "MoMo", 2, 300m);
        return inv;
    }

    [Fact]
    public void Cash_payment_returns_change()
    {
        var inv = Draft();
        Assert.Equal(745.8m, inv.GrandTotal);
        inv.Pay(PaymentMethod.Cash, 1_000m, "Cashier", DateTime.UtcNow);
        Assert.Equal(InvoiceStatus.Paid, inv.Status);
        Assert.Equal(254.2m, inv.ChangeReturned);
    }

    [Fact]
    public void Cash_short_of_the_total_is_rejected() =>
        Assert.Throws<DomainException>(() => Draft().Pay(PaymentMethod.Cash, 500m, "Cashier", DateTime.UtcNow));

    [Fact]
    public void Advance_reduces_amount_due()
    {
        var inv = Draft();
        inv.SetAdvancePaid(500m);
        Assert.Equal(245.8m, inv.AmountDue);
    }

    [Fact]
    public void Paid_invoice_cannot_be_changed()
    {
        var inv = Draft();
        inv.Pay(PaymentMethod.Card, 0, "Cashier", DateTime.UtcNow);
        Assert.Throws<DomainException>(() => inv.AddLine("Restaurant", "Tea", 1, 80m));
    }
}

public class PackageBookingTests
{
    private static readonly DateOnly Today = new(2026, 12, 18);

    private static Booking BookingFor(int nights) => Booking.Create("GVR1", BookingSource.Online, ContactDetails.Create("Guest", null, "1"),
        StayPeriod.Create(Today, Today.AddDays(nights)), TaxPolicy.NepalDefault, null, null, Today);

    private static GodValley.Domain.Packages.Package FourNightPackage() =>
        new("P4", "Adventure Escape", 8_000m, durationDays: 5, durationNights: 4);

    [Fact]
    public void Package_requires_at_least_its_number_of_nights() =>
        Assert.Throws<DomainException>(() => BookingFor(1).SetPackage(FourNightPackage(), 2));

    [Fact]
    public void Package_stay_can_be_longer_than_the_package()
    {
        var booking = BookingFor(6);
        booking.SetPackage(FourNightPackage(), 2);
        Assert.Equal(6, booking.Nights);
    }

    [Fact]
    public void Package_with_matching_nights_is_accepted()
    {
        var booking = BookingFor(4);
        booking.SetPackage(FourNightPackage(), 2);
        Assert.Equal("Adventure Escape", booking.PackageTitle);
    }
}

public class BookingOwnershipTests
{
    private static Booking NewBooking() => Booking.Create("GVR9", BookingSource.Online, ContactDetails.Create("Guest", "g@example.com", "1"),
        StayPeriod.Create(new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 21)), TaxPolicy.NepalDefault, null, null, new DateOnly(2026, 12, 18));

    [Fact]
    public void Guest_booking_can_be_linked_to_an_account()
    {
        var b = NewBooking();
        b.LinkToCustomer("user-1");
        Assert.Equal("user-1", b.CustomerUserId);
    }

    [Fact]
    public void Booking_owned_by_another_account_cannot_be_linked()
    {
        var b = NewBooking();
        b.LinkToCustomer("user-1");
        Assert.Throws<DomainException>(() => b.LinkToCustomer("user-2"));
    }

    [Fact]
    public void Booking_linked_by_mistake_can_be_moved_to_the_right_account()
    {
        var b = NewBooking();
        b.LinkToCustomer("user-1", "GVC000001");
        b.UnlinkCustomer();
        Assert.Null(b.CustomerUserId);
        Assert.Null(b.CustomerCode);
        b.LinkToCustomer("user-2", "GVC000002");
        Assert.Equal("GVC000002", b.CustomerCode);
    }

    [Fact]
    public void Restaurant_order_takes_the_name_of_the_linked_customer_and_drops_it_when_unlinked()
    {
        var o = FoodOrder.ForTable("GVO1", new DiningTable("Table 1", "T1", 4), "Someone", null, null, new Actor("w1", "Waiter"));
        o.LinkCustomer("user-1", "GVC000001", "Ram Thapa", "9801234567");
        Assert.Equal(("GVC000001", "Ram Thapa", "9801234567"), (o.CustomerCode, o.CustomerName, o.CustomerPhone));
        o.UnlinkCustomer();
        Assert.Null(o.CustomerUserId);
        Assert.Null(o.CustomerName);
        Assert.Null(o.CustomerPhone);
    }
}

public class RoomTests
{
    private static RoomDetails Details(decimal rate = 3_000m) => new(rate, 2, 1) { Description = "Garden view", Amenities = ["WiFi"] };

    [Fact]
    public void Rooms_of_one_type_have_their_own_price_and_details()
    {
        var type = new Room("std", "Standard Room");
        var a = type.AddUnit("101", null, "1", Details());
        var b = type.AddUnit("102", null, "1", Details(3_500m));
        Assert.Equal("STD", type.Code);
        Assert.Equal((3_000m, 3_500m), (a.RatePerNight, b.RatePerNight));
        Assert.Equal("Garden view", a.Description);
    }

    [Fact]
    public void Room_can_change_type_and_keep_its_details()
    {
        var (from, to) = (new Room("STD", "Standard Room"), new Room("DLX", "Deluxe Room"));
        var unit = from.AddUnit("101", null, null, Details());
        from.MoveUnitTo(unit.Id, to);
        Assert.Empty(from.Units);
        Assert.Equal(to.Id, Assert.Single(to.Units).RoomId);
        Assert.Equal(3_000m, unit.RatePerNight);
    }
}

public class BranchTests
{
    private static readonly Guid Dharan = Guid.NewGuid(), Pokhara = Guid.NewGuid();
    private static RoomDetails At(Guid? branch) => new(3_000m, 2, 1) { BranchId = branch };

    [Fact]
    public void Two_branches_can_use_the_same_room_number_but_one_branch_cannot()
    {
        var type = new Room("STD", "Standard Room");
        type.AddUnit("101", null, null, At(Dharan));
        type.AddUnit("101", null, null, At(Pokhara));
        Assert.Throws<DomainException>(() => type.AddUnit("101", null, null, At(Pokhara)));
    }

    [Fact]
    public void Only_rooms_without_a_branch_are_placed()
    {
        var type = new Room("STD", "Standard Room");
        var (old, other) = (type.AddUnit("101", null, null, At(null)), type.AddUnit("102", null, null, At(Pokhara)));
        type.PlaceUnassignedUnits(Dharan);
        Assert.Equal((Dharan, Pokhara), (old.BranchId, other.BranchId));
    }

    [Fact]
    public void Inactive_or_hidden_branch_is_not_public()
    {
        var b = new Branch("Dharan", null);
        Assert.True(b.IsPublic);
        b.SetWebsite(false, 0);
        Assert.False(b.IsPublic);
        b.SetWebsite(true, 0);
        b.Update("Dharan", null, false);
        Assert.False(b.IsPublic);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://maps.example.com")]
    public void Map_link_must_be_https(string url) =>
        Assert.Throws<DomainException>(() => new Branch("Dharan", null).UpdateContact(null, null, null, url));
}

public class FoodOrderTests
{
    private static readonly Actor Waiter = new("u1", "Wanda Waiter");
    private static readonly Actor Cook = new("u2", "Kiran Kitchen");
    private static readonly DateTime Now = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);

    private static FoodOrder Order()
    {
        var order = FoodOrder.ForRoom("GVO1", Guid.NewGuid(), "GVR1", "101", "Guest", null, null, Waiter);
        order.AddItem(new Dish("Momo", Guid.NewGuid(), 300m), 2, null, PrepStation.Kitchen, Waiter);
        order.AddItem(new Dish("Tea", Guid.NewGuid(), 80m), 1, null, PrepStation.Bar, Waiter);
        return order;
    }

    private static FoodOrder Ticketed()
    {
        var order = Order();
        order.IssueTicket(PrepStation.Kitchen, "KOT1", Now);
        order.IssueTicket(PrepStation.Bar, "BOT1", Now);
        return order;
    }

    [Fact]
    public void Dish_without_a_ticket_cannot_be_served()
    {
        var order = Order();
        Assert.Throws<DomainException>(() => order.ServeItem(order.Items.First().Id, Cook, Now));
    }

    [Fact]
    public void Order_cannot_be_settled_while_a_dish_is_cooking()
    {
        var order = Ticketed();
        Assert.Throws<DomainException>(() => order.ChargeToRoom());
        order.ServeAll(Cook, Now, "KOT1");
        Assert.Throws<DomainException>(() => order.ChargeToRoom());
        order.ServeAll(Waiter, Now);
        order.ChargeToRoom();
        Assert.Equal(FoodOrderStatus.ChargedToRoom, order.Status);
    }

    [Fact]
    public void Serving_records_who_did_it_and_paying_keeps_it()
    {
        var order = Ticketed();
        order.ServeAll(Cook, Now, "KOT1");
        order.ServeAll(Waiter, Now);
        order.ChargeToRoom();
        order.MarkSettledWithRoomBill(Guid.NewGuid());
        Assert.Equal("Wanda Waiter", order.PlacedByName);
        Assert.Equal("Kiran Kitchen", order.Items.Single(i => i.Title == "Momo").ServedByName);
        Assert.Equal("Wanda Waiter", order.Items.Single(i => i.Title == "Tea").ServedByName);
    }

    [Fact]
    public void Dish_cannot_be_served_twice_but_can_go_back_to_cooking()
    {
        var order = Ticketed();
        var momo = order.Items.First(i => i.Title == "Momo");
        order.ServeItem(momo.Id, Cook, Now);
        Assert.Throws<DomainException>(() => order.ServeItem(momo.Id, Waiter, Now));
        order.ReturnItemToCooking(momo.Id);
        Assert.Equal(FoodItemStatus.Cooking, momo.Status);
        Assert.Null(momo.ServedByName);
    }

    [Fact]
    public void Dishes_added_later_go_on_a_new_ticket()
    {
        var order = Ticketed();
        order.AddItem(new Dish("Soup", Guid.NewGuid(), 200m), 1, null, PrepStation.Kitchen, Waiter);
        Assert.Equal("Soup", Assert.Single(order.IssueTicket(PrepStation.Kitchen, "KOT2", Now)).Title);
    }
}
