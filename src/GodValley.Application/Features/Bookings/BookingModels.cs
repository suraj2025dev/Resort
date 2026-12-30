using System.ComponentModel.DataAnnotations;
using GodValley.Application.Common;
using GodValley.Application.Features.Customers;
using GodValley.Application.Features.Packages;
using GodValley.Application.Features.Rooms;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;

namespace GodValley.Application.Features.Bookings;

public sealed record RoomAvailabilityDto(RoomCardDto Room, int FreeRooms)
{
    public int ReservedRooms { get; init; }
    /// <summary>Rooms in bookings that staff have not confirmed yet.</summary>
    public int OnHoldRooms { get; init; }
}

/// <summary>
/// The night that starts on a date, for a room card. <paramref name="State"/> is only Reserved or OnHold when no room is left;
/// OnHold if one of them may still come free. Null when the rooms can't be booked at all, for example under maintenance.
/// </summary>
public sealed record RoomNightDto(DateOnly Date, int FreeRooms, int AllRooms, HoldState? State)
{
    /// <summary>Some rooms of this kind are taken, but not all.</summary>
    public bool IsPartlyTaken => FreeRooms > 0 && FreeRooms < AllRooms;
}

public class GuestInput
{
    [Required(ErrorMessage = "Full name is required"), StringLength(200)] public string FullName { get; set; } = "";
    [Required(ErrorMessage = "Email is required"), EmailAddress] public string Email { get; set; } = "";
    [Required(ErrorMessage = "Contact number is required"), StringLength(30)] public string Phone { get; set; } = "";
    [StringLength(300)] public string? Address { get; set; }
    [StringLength(100)] public string? Country { get; set; } = "Nepal";
    [StringLength(100)] public string? City { get; set; }
    [StringLength(20)] public string? ZipCode { get; set; }

    /// <summary>The contact details of a registered customer, so staff don't have to type them.</summary>
    public static GuestInput From(CustomerDto c) => new()
    {
        FullName = c.FullName, Email = c.Email ?? "", Phone = c.Phone ?? "", Address = c.Address, City = c.City, ZipCode = c.ZipCode,
        Country = string.IsNullOrWhiteSpace(c.Country) ? "Nepal" : c.Country,
    };

    public ContactDetails ToContact() => ContactDetails.Create(FullName, Email, Phone, Address, Country, City, ZipCode);
}

public class BookingRoomRequest
{
    /// <summary>The room card chosen (<see cref="RoomCardDto.Id"/>): any free room of the same type, price and occupancy.</summary>
    public Guid RoomId { get; set; }
    public int Quantity { get; set; } = 1;
    /// <summary>How many of the rooms were added by choosing a package. Only used by the booking forms.</summary>
    public int FromPackage { get; set; }
    public int Adults { get; set; } = 2;
    public int Children { get; set; }
}

public class BookingServiceRequest
{
    public Guid ServiceId { get; set; }
    public int Quantity { get; set; } = 1;
}

/// <summary>The package as agreed with one guest, instead of the catalogue version. Only staff can set it.</summary>
public class PackageCustomisation
{
    public string Title { get; set; } = "";
    public decimal RatePerPerson { get; set; }
    public List<PackageLineInput> Items { get; set; } = [];

    public decimal Total(int guests, int nights) => RatePerPerson * guests + Items.Sum(i => i.Total(guests, nights));
}

/// <summary>Changes the package of a booking that already exists.</summary>
public class ChangePackageCommand
{
    public Guid BookingId { get; set; }
    /// <summary>The catalogue package it started from, if any.</summary>
    public Guid? PackageId { get; set; }
    public PackageCustomisation Package { get; set; } = new();
    /// <summary>Room lines the guest no longer needs, for example after swapping to another room type.</summary>
    public List<Guid> ReleaseRoomLineIds { get; set; } = [];
}

public sealed record PackageChangeDto(decimal PackageTotal, decimal RoomsTotal, decimal ServicesTotal, PriceBreakdown Price, decimal AmountPaid,
    IReadOnlyList<string> Rooms);

public class PlaceBookingCommand
{
    public BookingSource Source { get; set; } = BookingSource.Online;
    /// <summary>The registered customer: the one signed in on the website, or the one staff looked up.</summary>
    public string? CustomerUserId { get; set; }
    /// <summary>Network address of the website visitor, when it is known, to limit how many bookings one visitor can make.</summary>
    public string? VisitorAddress { get; set; }
    /// <summary>The location the guest chose. All rooms must be there.</summary>
    public Guid? BranchId { get; set; }
    public GuestInput Guest { get; set; } = new();
    public DateOnly CheckIn { get; set; }
    public DateOnly CheckOut { get; set; }
    public List<BookingRoomRequest> Rooms { get; set; } = [];
    public Guid? PackageId { get; set; }
    /// <summary>Set by staff to change the package for this guest, or to make one up when <see cref="PackageId"/> is null.</summary>
    public PackageCustomisation? CustomPackage { get; set; }
    public List<BookingServiceRequest> Services { get; set; } = [];
    [StringLength(2000)] public string? SpecialRequest { get; set; }
    public decimal AdvancePayment { get; set; }
    public PaymentMethod AdvancePaymentMethod { get; set; } = PaymentMethod.Cash;
}

public sealed record QuoteLineDto(string Description, string Detail, decimal Amount);

public sealed record BookingQuoteDto(DateOnly CheckIn, DateOnly CheckOut, int Nights, int Adults, int Children, int RoomCount,
    IReadOnlyList<QuoteLineDto> Lines, PriceBreakdown Price, IReadOnlyList<string> Problems)
{
    public bool IsBookable => Problems.Count == 0 && Lines.Count > 0;
}

public sealed record BookingListItemDto(Guid Id, string Code, string GuestName, string? Phone, string? Email, DateOnly CheckIn,
    DateOnly CheckOut, int Nights, int Adults, int Children, int RoomCount, string RoomSummary, string? PackageTitle,
    string? SpecialRequest, BookingStatus Status, PaymentStatus PaymentStatus, decimal GrandTotal, decimal AmountPaid,
    BookingSource Source, DateTime CreatedAtUtc, IReadOnlyList<BookingRoomLineDto> RoomLines)
{
    public string? CustomerCode { get; init; }
    public string? BranchName { get; init; }
}

public sealed record BookingRoomLineDto(string RoomName, int Quantity, string RoomNumbers, decimal RatePerNight, decimal LineTotal);

public class BookingFilter
{
    public string? Search { get; set; }
    public BookingStatus? Status { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public bool PackageOnly { get; set; }
    public Guid? BranchId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 15;
}
