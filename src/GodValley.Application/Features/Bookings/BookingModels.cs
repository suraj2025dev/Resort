using System.ComponentModel.DataAnnotations;
using GodValley.Application.Features.Rooms;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;

namespace GodValley.Application.Features.Bookings;

public sealed record RoomAvailabilityDto(RoomCardDto Room, int FreeRooms);

public class GuestInput
{
    [Required(ErrorMessage = "Full name is required"), StringLength(200)] public string FullName { get; set; } = "";
    [Required(ErrorMessage = "Email is required"), EmailAddress] public string Email { get; set; } = "";
    [Required(ErrorMessage = "Contact number is required"), StringLength(30)] public string Phone { get; set; } = "";
    [StringLength(300)] public string? Address { get; set; }
    [StringLength(100)] public string? Country { get; set; } = "Nepal";
    [StringLength(100)] public string? City { get; set; }
    [StringLength(20)] public string? ZipCode { get; set; }

    public ContactDetails ToContact() => ContactDetails.Create(FullName, Email, Phone, Address, Country, City, ZipCode);
}

public class BookingRoomRequest
{
    /// <summary>The room card chosen (<see cref="RoomCardDto.Id"/>): any free room of the same type, price and occupancy.</summary>
    public Guid RoomId { get; set; }
    public int Quantity { get; set; } = 1;
    public int Adults { get; set; } = 2;
    public int Children { get; set; }
}

public class BookingServiceRequest
{
    public Guid ServiceId { get; set; }
    public int Quantity { get; set; } = 1;
}

public class PlaceBookingCommand
{
    public BookingSource Source { get; set; } = BookingSource.Online;
    public string? CustomerUserId { get; set; }
    /// <summary>The location the guest chose. All rooms must be there.</summary>
    public Guid? BranchId { get; set; }
    public GuestInput Guest { get; set; } = new();
    public DateOnly CheckIn { get; set; }
    public DateOnly CheckOut { get; set; }
    public List<BookingRoomRequest> Rooms { get; set; } = [];
    public Guid? PackageId { get; set; }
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
