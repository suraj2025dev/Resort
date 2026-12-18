using GodValley.Domain.Common;

namespace GodValley.Domain.Settings;

/// <summary>Resort-wide settings: contact details shown on the website and invoices, and tax rates.</summary>
public class ResortProfile : AggregateRoot
{
    public string Name { get; private set; } = "God Valley Resort & Restaurant";
    public string? Address { get; private set; }
    public string? Phones { get; private set; }
    public string? InfoEmail { get; private set; }
    public string? ReservationEmail { get; private set; }
    public string? PanVatNumber { get; private set; }
    public string? FacebookUrl { get; private set; }
    public string? InstagramUrl { get; private set; }
    public string? TripAdvisorUrl { get; private set; }
    public string? MapEmbedUrl { get; private set; }
    public decimal ServiceChargeRate { get; private set; } = 0.10m;
    public decimal VatRate { get; private set; } = 0.13m;
    public TimeOnly CheckInTime { get; private set; } = new(14, 0);
    public TimeOnly CheckOutTime { get; private set; } = new(12, 0);
    public TimeOnly RestaurantOpens { get; private set; } = new(7, 0);
    public TimeOnly RestaurantCloses { get; private set; } = new(22, 0);

    public TaxPolicy TaxPolicy => new(ServiceChargeRate, VatRate);

    public void UpdateContact(string name, string? address, string? phones, string? infoEmail, string? reservationEmail,
        string? panVat, string? facebook, string? instagram, string? tripAdvisor, string? mapEmbedUrl)
    {
        Name = Guard.NotEmpty(name, "Resort name", 150);
        Address = Guard.Optional(address, "Address", 300);
        Phones = Guard.Optional(phones, "Phones", 300);
        InfoEmail = Guard.Optional(infoEmail, "Info email", 200);
        ReservationEmail = Guard.Optional(reservationEmail, "Reservation email", 200);
        PanVatNumber = Guard.Optional(panVat, "PAN/VAT", 30);
        FacebookUrl = Guard.Optional(facebook, "Facebook", 300);
        InstagramUrl = Guard.Optional(instagram, "Instagram", 300);
        TripAdvisorUrl = Guard.Optional(tripAdvisor, "TripAdvisor", 300);
        MapEmbedUrl = Guard.Optional(mapEmbedUrl, "Map URL", 1000);
    }

    public void UpdateOperations(decimal serviceChargeRate, decimal vatRate, TimeOnly checkIn, TimeOnly checkOut,
        TimeOnly restaurantOpens, TimeOnly restaurantCloses)
    {
        if (serviceChargeRate is < 0 or > 0.5m) throw new DomainException("Service charge must be between 0% and 50%.");
        if (vatRate is < 0 or > 0.5m) throw new DomainException("VAT must be between 0% and 50%.");
        if (restaurantCloses <= restaurantOpens) throw new DomainException("Restaurant closing time must be after opening time.");
        ServiceChargeRate = serviceChargeRate;
        VatRate = vatRate;
        CheckInTime = checkIn;
        CheckOutTime = checkOut;
        RestaurantOpens = restaurantOpens;
        RestaurantCloses = restaurantCloses;
    }
}

/// <summary>A reason staff can pick when cancelling a booking or an order.</summary>
public class CancellationReason : AggregateRoot
{
    public string Code { get; private set; } = "";
    public string Reason { get; private set; } = "";
    public CancellationScope Scope { get; private set; }

    private CancellationReason() { }

    public CancellationReason(string code, string reason, CancellationScope scope) => Update(code, reason, scope);

    public void Update(string code, string reason, CancellationScope scope)
    {
        Code = Guard.NotEmpty(code, "Code", 20).ToUpperInvariant();
        Reason = Guard.NotEmpty(reason, "Reason", 200);
        Scope = scope;
    }
}

public enum CancellationScope { Any = 0, Booking = 1, FoodOrder = 2, TableReservation = 3 }
