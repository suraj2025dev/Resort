namespace GodValley.Domain.Common;

/// <summary>Contact details of a guest or customer, captured at the time of a booking or order.</summary>
public sealed record ContactDetails
{
    public string FullName { get; init; } = "";
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? AlternatePhone { get; init; }
    public string? Address { get; init; }
    public string? Country { get; init; }
    public string? City { get; init; }
    public string? ZipCode { get; init; }
    public string? PanVatNumber { get; init; }

    private ContactDetails() { }

    public static ContactDetails Create(string fullName, string? email, string? phone, string? address = null,
        string? country = null, string? city = null, string? zipCode = null, string? alternatePhone = null,
        string? panVatNumber = null)
    {
        email = Guard.Optional(email, "Email", 200);
        if (email is not null && !email.Contains('@')) throw new DomainException("Email address is not valid.");
        return new ContactDetails
        {
            FullName = Guard.NotEmpty(fullName, "Full name", 200),
            Email = email,
            Phone = Guard.Optional(phone, "Contact number", 30),
            AlternatePhone = Guard.Optional(alternatePhone, "Alternative contact", 30),
            Address = Guard.Optional(address, "Address", 300),
            Country = Guard.Optional(country, "Country", 100),
            City = Guard.Optional(city, "City", 100),
            ZipCode = Guard.Optional(zipCode, "ZIP code", 20),
            PanVatNumber = Guard.Optional(panVatNumber, "PAN/VAT number", 30),
        };
    }

    public static ContactDetails WalkIn() => new() { FullName = "Walk-in guest" };
}

/// <summary>A hotel stay from check-in date to check-out date. Nights = days between them.</summary>
public sealed record StayPeriod
{
    public DateOnly CheckIn { get; init; }
    public DateOnly CheckOut { get; init; }
    public int Nights => CheckOut.DayNumber - CheckIn.DayNumber;

    private StayPeriod() { }

    public static StayPeriod Create(DateOnly checkIn, DateOnly checkOut)
    {
        if (checkOut <= checkIn) throw new DomainException("Check-out must be after check-in.");
        if (checkOut.DayNumber - checkIn.DayNumber > 60) throw new DomainException("A single booking can cover at most 60 nights.");
        return new StayPeriod { CheckIn = checkIn, CheckOut = checkOut };
    }

    public bool Overlaps(DateOnly checkIn, DateOnly checkOut) => CheckIn < checkOut && checkIn < CheckOut;
}

/// <summary>Number of adults and children.</summary>
public sealed record Occupancy
{
    public int Adults { get; init; }
    public int Children { get; init; }
    public int Total => Adults + Children;

    private Occupancy() { }

    public static Occupancy Create(int adults, int children)
    {
        if (adults < 1) throw new DomainException("At least one adult is required.");
        Guard.NotNegative(children, "Children");
        return new Occupancy { Adults = adults, Children = children };
    }

    public override string ToString() =>
        $"{Adults} Adult{(Adults == 1 ? "" : "s")}{(Children > 0 ? $", {Children} Child{(Children == 1 ? "" : "ren")}" : "")}";
}
