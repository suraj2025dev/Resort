using GodValley.Domain.Common;

namespace GodValley.Domain.Packages;

/// <summary>A holiday package such as "Jungle Cruise Expedition" or "Winter Package", priced per person.</summary>
public class Package : AggregateRoot
{
    public string Code { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string? Subtitle { get; private set; }
    public string? Category { get; private set; }
    public string? Description { get; private set; }
    public int DurationDays { get; private set; }
    public int DurationNights { get; private set; }
    public decimal RatePerPerson { get; private set; }
    public List<string> Inclusions { get; private set; } = [];
    public List<string> Images { get; private set; } = [];
    public bool IsActive { get; private set; } = true;
    public int DisplayOrder { get; private set; }

    public string Duration => $"{DurationNights} Night{(DurationNights == 1 ? "" : "s")} / {DurationDays} Day{(DurationDays == 1 ? "" : "s")}";
    public string? CoverImage => Images.FirstOrDefault();

    private Package() { }

    public Package(string code, string title, decimal ratePerPerson, int durationDays, int durationNights)
    {
        Code = Guard.NotEmpty(code, "Code", 20).ToUpperInvariant();
        Update(title, null, null, null, ratePerPerson, durationDays, durationNights);
    }

    public void Update(string title, string? subtitle, string? category, string? description, decimal ratePerPerson,
        int durationDays, int durationNights)
    {
        Title = Guard.NotEmpty(title, "Title", 150);
        Subtitle = Guard.Optional(subtitle, "Subtitle", 200);
        Category = Guard.Optional(category, "Category", 100);
        Description = Guard.Optional(description, "Description", 6000);
        if (ratePerPerson <= 0) throw new DomainException("Package rate must be greater than zero.");
        RatePerPerson = ratePerPerson;
        DurationDays = Guard.Positive(durationDays, "Days");
        DurationNights = Guard.NotNegative(durationNights, "Nights");
        if (DurationNights > DurationDays) throw new DomainException("Nights cannot be more than days.");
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
