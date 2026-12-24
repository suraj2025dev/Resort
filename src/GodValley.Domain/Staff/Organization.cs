using GodValley.Domain.Common;

namespace GodValley.Domain.Staff;

/// <summary>
/// A resort location. Staff, rooms and restaurant tables belong to a branch, and its contact details are shown on the
/// website when there is more than one.
/// </summary>
public class Branch : AggregateRoot
{
    public string Title { get; private set; } = "";
    public string? Address { get; private set; }
    public bool IsActive { get; private set; } = true;
    /// <summary>One or more phone numbers, separated by commas.</summary>
    public string? Phones { get; private set; }
    public string? InfoEmail { get; private set; }
    public string? ReservationEmail { get; private set; }
    /// <summary>The map on the contact page. Without one, the page shows the address on Google Maps.</summary>
    public string? MapEmbedUrl { get; private set; }
    public bool ShowMap { get; private set; } = true;
    /// <summary>Off for places guests don't visit, such as a head office.</summary>
    public bool ShowOnWebsite { get; private set; } = true;
    public int DisplayOrder { get; private set; }
    /// <summary>Guests can see it on the website and choose it when booking.</summary>
    public bool IsPublic => IsActive && ShowOnWebsite;

    private Branch() { }
    public Branch(string title, string? address, bool isActive = true) => Update(title, address, isActive);

    public void Update(string title, string? address, bool isActive)
    {
        Title = Guard.NotEmpty(title, "Branch title", 100);
        Address = Guard.Optional(address, "Address", 300);
        IsActive = isActive;
    }

    public void UpdateContact(string? phones, string? infoEmail, string? reservationEmail, string? mapEmbedUrl, bool showMap = true)
    {
        Phones = Guard.Optional(phones, "Phone numbers", 300);
        InfoEmail = Guard.Optional(infoEmail, "Info email", 200);
        ReservationEmail = Guard.Optional(reservationEmail, "Reservation email", 200);
        var map = Guard.Optional(mapEmbedUrl, "Map link", 1000);
        if (map is not null && !(Uri.TryCreate(map, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
            throw new DomainException("The map link must start with https://. In Google Maps choose Share > Embed a map and paste the link from there.");
        MapEmbedUrl = map;
        ShowMap = showMap;
    }

    public void SetWebsite(bool showOnWebsite, int displayOrder)
    {
        ShowOnWebsite = showOnWebsite;
        DisplayOrder = displayOrder;
    }
}

public class Department : AggregateRoot
{
    public string Title { get; private set; } = "";
    public string Code { get; private set; } = "";

    private Department() { }
    public Department(string title, string code) => Update(title, code);

    public void Update(string title, string code)
    {
        Title = Guard.NotEmpty(title, "Department title", 100);
        Code = Guard.NotEmpty(code, "Short code", 20).ToUpperInvariant();
    }
}

public class Designation : AggregateRoot
{
    public string Title { get; private set; } = "";
    public string Code { get; private set; } = "";

    // A designation is a job title only. Branch and department belong to each staff member.
    private Designation() { }
    public Designation(string title, string code) => Update(title, code);

    public void Update(string title, string code)
    {
        Title = Guard.NotEmpty(title, "Designation title", 100);
        Code = Guard.NotEmpty(code, "Short code", 20).ToUpperInvariant();
    }
}
