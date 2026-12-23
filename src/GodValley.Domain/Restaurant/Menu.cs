using GodValley.Domain.Common;

namespace GodValley.Domain.Restaurant;

public class FoodCategory : AggregateRoot
{
    public string Title { get; private set; } = "";
    public string ShortCode { get; private set; } = "";
    public int DisplayOrder { get; private set; }
    /// <summary>Where dishes of this category are prepared: the kitchen (KOT) or the bar (BOT).</summary>
    public PrepStation Station { get; private set; } = PrepStation.Kitchen;

    private FoodCategory() { }

    public FoodCategory(string title, string shortCode, int displayOrder = 0, PrepStation station = PrepStation.Kitchen) =>
        Update(title, shortCode, displayOrder, station);

    public void Update(string title, string shortCode, int displayOrder, PrepStation station = PrepStation.Kitchen)
    {
        Title = Guard.NotEmpty(title, "Category title", 100);
        ShortCode = Guard.NotEmpty(shortCode, "Short code", 20).ToUpperInvariant();
        DisplayOrder = displayOrder;
        Station = station;
    }
}

/// <summary>Kitchen gets Kitchen Order Tickets (KOT); the bar gets Bar Order Tickets (BOT).</summary>
public enum PrepStation { Kitchen = 0, Bar = 1 }

public class Dish : AggregateRoot
{
    public string Title { get; private set; } = "";
    public Guid CategoryId { get; private set; }
    public FoodCategory? Category { get; private set; }
    public string? Description { get; private set; }
    public decimal Rate { get; private set; }
    public string? Image { get; private set; }
    public bool IsAvailable { get; private set; } = true;
    public bool IsChefSpecial { get; private set; }

    private Dish() { }

    public Dish(string title, Guid categoryId, decimal rate) => Update(title, categoryId, null, rate, true, false);

    public void Update(string title, Guid categoryId, string? description, decimal rate, bool isAvailable, bool isChefSpecial)
    {
        Title = Guard.NotEmpty(title, "Dish title", 150);
        if (categoryId == Guid.Empty) throw new DomainException("Category is required.");
        CategoryId = categoryId;
        Description = Guard.Optional(description, "Description", 1000);
        if (rate <= 0) throw new DomainException("Rate must be greater than zero.");
        Rate = rate;
        IsAvailable = isAvailable;
        IsChefSpecial = isChefSpecial;
    }

    public void SetImage(string? image) => Image = image;
}

public class DiningTable : AggregateRoot, IBranchOwned
{
    public string Title { get; private set; } = "";
    public string ShortCode { get; private set; } = "";
    public int Capacity { get; private set; }
    public bool IsActive { get; private set; } = true;
    /// <summary>The branch the table is in. Empty only while the resort has no branches.</summary>
    public Guid? BranchId { get; private set; }

    private DiningTable() { }

    public DiningTable(string title, string shortCode, int capacity) => Update(title, shortCode, capacity, true);

    public void Update(string title, string shortCode, int capacity, bool isActive)
    {
        Title = Guard.NotEmpty(title, "Table name", 50);
        ShortCode = Guard.NotEmpty(shortCode, "Short code", 20).ToUpperInvariant();
        Capacity = Guard.Positive(capacity, "Capacity");
        IsActive = isActive;
    }

    public void SetBranch(Guid? branchId) => BranchId = branchId;
}

public enum TableState { Open = 0, Occupied = 1, Reserved = 2 }
