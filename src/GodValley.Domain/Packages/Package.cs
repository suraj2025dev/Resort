using GodValley.Domain.Common;

namespace GodValley.Domain.Packages;

/// <summary>
/// A holiday package such as "Jungle Cruise Expedition" or "Winter Package": a mix of rooms, services and other items, each
/// with the package's own price, plus an optional base price per person.
/// </summary>
public class Package : AggregateRoot
{
    private readonly List<PackageItem> _items = [];

    public string Code { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string? Subtitle { get; private set; }
    public string? Description { get; private set; }
    public int DurationDays { get; private set; }
    public int DurationNights { get; private set; }
    /// <summary>Base price per person, added to the prices of the items. Zero when the items carry the whole price.</summary>
    public decimal RatePerPerson { get; private set; }
    /// <summary>The number of guests the advertised price is worked out for.</summary>
    public int PricedForGuests { get; private set; } = 2;
    public IReadOnlyCollection<PackageItem> Items => _items;
    public List<string> Inclusions { get; private set; } = [];
    public List<string> Images { get; private set; } = [];
    public bool IsActive { get; private set; } = true;
    public int DisplayOrder { get; private set; }

    public string Duration => $"{DurationNights} Night{(DurationNights == 1 ? "" : "s")} / {DurationDays} Day{(DurationDays == 1 ? "" : "s")}";
    public string? CoverImage => Images.FirstOrDefault();

    /// <summary>The package price for a party and stay, before service charge and VAT.</summary>
    public decimal PriceFor(int guests, int nights) => RatePerPerson * guests + _items.Sum(i => i.LineTotal(guests, nights));

    /// <summary>The advertised price: the package's own nights shared by <see cref="PricedForGuests"/> guests.</summary>
    public decimal PricePerPerson => _items.Count == 0 ? RatePerPerson
        : Math.Round(PriceFor(PricedForGuests, Math.Max(1, DurationNights)) / PricedForGuests, 2, MidpointRounding.AwayFromZero);

    public bool IncludesRooms => _items.Any(i => i.Kind == PackageItemKind.Room);

    /// <summary>What a guest gets: the items first, then the extra inclusions written as text.</summary>
    public IReadOnlyList<string> Contents =>
        _items.OrderBy(i => i.DisplayOrder).Select(i => i.Label).Concat(Inclusions).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private Package() { }

    public Package(string code, string title, decimal ratePerPerson, int durationDays, int durationNights)
    {
        Code = Guard.NotEmpty(code, "Code", 20).ToUpperInvariant();
        Update(title, null, null, ratePerPerson, durationDays, durationNights);
    }

    public void Update(string title, string? subtitle, string? description, decimal ratePerPerson,
        int durationDays, int durationNights)
    {
        Title = Guard.NotEmpty(title, "Title", 150);
        Subtitle = Guard.Optional(subtitle, "Subtitle", 200);
        Description = Guard.Optional(description, "Description", 6000);
        RatePerPerson = Guard.NotNegative(ratePerPerson, "Package rate");
        DurationDays = Guard.Positive(durationDays, "Days");
        DurationNights = Guard.NotNegative(durationNights, "Nights");
        if (DurationNights > DurationDays) throw new DomainException("Nights cannot be more than days.");
    }

    public void SetItems(IEnumerable<PackageLineData> items, int pricedForGuests)
    {
        PricedForGuests = Guard.Positive(pricedForGuests, "Guests the price is for");
        PackageLine.Sync(_items, items, () => new PackageItem(Id));
        if (PricePerPerson <= 0) throw new DomainException("Give the package a price: a base price per person, or a price on at least one item.");
    }

    public void SetInclusions(IEnumerable<string> items) =>
        Inclusions = items.Select(i => i.Trim()).Where(i => i.Length > 0).Distinct().Take(60).ToList();

    public void SetImages(IEnumerable<string> images) => Images = images.Where(i => !string.IsNullOrWhiteSpace(i)).Take(10).ToList();

    public void SetVisibility(bool isActive, int displayOrder)
    {
        IsActive = isActive;
        DisplayOrder = displayOrder;
    }
}
