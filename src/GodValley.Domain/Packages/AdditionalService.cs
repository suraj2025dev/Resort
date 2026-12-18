using GodValley.Domain.Common;

namespace GodValley.Domain.Packages;

/// <summary>An extra that can be added to a stay, such as Breakfast, Airport Transport or SPA.</summary>
public class AdditionalService : AggregateRoot
{
    public string Code { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string? Category { get; private set; }
    public string? Description { get; private set; }
    public string? Image { get; private set; }
    public decimal Rate { get; private set; }
    public ServicePricingUnit PricingUnit { get; private set; }
    public bool IsActive { get; private set; } = true;
    public bool IsBestseller { get; private set; }

    private AdditionalService() { }

    public AdditionalService(string code, string title, decimal rate, ServicePricingUnit pricingUnit)
    {
        Code = Guard.NotEmpty(code, "Code", 20).ToUpperInvariant();
        Update(title, null, null, rate, pricingUnit, true, false);
    }

    public void Update(string title, string? category, string? description, decimal rate, ServicePricingUnit pricingUnit,
        bool isActive, bool isBestseller)
    {
        Title = Guard.NotEmpty(title, "Title", 150);
        Category = Guard.Optional(category, "Category", 100);
        Description = Guard.Optional(description, "Description", 3000);
        Rate = Guard.NotNegative(rate, "Rate");
        PricingUnit = pricingUnit;
        IsActive = isActive;
        IsBestseller = isBestseller;
    }

    public void SetImage(string? image) => Image = image;

    public string UnitLabel => PricingUnit switch
    {
        ServicePricingUnit.PerGuest => "per guest",
        ServicePricingUnit.PerVehicle => "per vehicle",
        ServicePricingUnit.PerGuestPerNight => "per guest per night",
        _ => "per booking",
    };
}

public enum ServicePricingUnit
{
    PerBooking = 0,
    PerGuest = 1,
    PerVehicle = 2,
    PerGuestPerNight = 3,
}
