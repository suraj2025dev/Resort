using GodValley.Domain.Common;

namespace GodValley.Domain.Packages;

/// <summary>What a package line is made of.</summary>
public enum PackageItemKind { Room = 0, Service = 1, Other = 2 }

/// <summary>How the package's own price for a line is counted.</summary>
public enum PackagePriceUnit { Once = 0, PerGuest = 1, PerNight = 2, PerGuestPerNight = 3 }

/// <summary>
/// The values of one package line. <paramref name="SourceId"/> is the room type or additional service it stands for;
/// <paramref name="Id"/> is set when an existing line is being changed.
/// </summary>
public sealed record PackageLineData(Guid? Id, PackageItemKind Kind, Guid? SourceId, string Title, int Quantity, decimal Price, PackagePriceUnit Unit);

/// <summary>
/// One room, service or other item inside a package. Its price belongs to the package: it is not linked to the price
/// of the room or service, and changing either one leaves the other as it is.
/// </summary>
public abstract class PackageLine : Entity
{
    public PackageItemKind Kind { get; private set; }
    public Guid? SourceId { get; private set; }
    public string Title { get; private set; } = "";
    public int Quantity { get; private set; }
    public decimal Price { get; private set; }
    public PackagePriceUnit Unit { get; private set; }
    public int DisplayOrder { get; private set; }

    /// <summary>What a guest reads, without the price: "2 x Deluxe Room" or "Breakfast".</summary>
    public string Label => Kind == PackageItemKind.Room || Quantity > 1 ? $"{Quantity} x {Title}" : Title;

    public decimal LineTotal(int guests, int nights) => LineTotal(Quantity, Price, Unit, guests, nights);

    public static decimal LineTotal(int quantity, decimal price, PackagePriceUnit unit, int guests, int nights) => quantity * price * unit switch
    {
        PackagePriceUnit.PerGuest => guests,
        PackagePriceUnit.PerNight => nights,
        PackagePriceUnit.PerGuestPerNight => guests * nights,
        _ => 1,
    };

    private void Set(PackageLineData d, int order)
    {
        Title = Guard.NotEmpty(d.Title, "Item name", 150);
        if (d.Kind != PackageItemKind.Other && d.SourceId is null) throw new DomainException($"Choose the room type or service for {Title}.");
        // A guest can stay longer than the package, so a room priced once would give the extra nights away.
        if (d.Kind == PackageItemKind.Room && d.Unit is not (PackagePriceUnit.PerNight or PackagePriceUnit.PerGuestPerNight))
            throw new DomainException($"The package price of {Title} must be per night or per guest per night.");
        Kind = d.Kind;
        SourceId = d.Kind == PackageItemKind.Other ? null : d.SourceId;
        Quantity = Guard.Positive(d.Quantity, $"Quantity of {Title}");
        Price = Guard.NotNegative(d.Price, $"Price of {Title}");
        Unit = d.Unit;
        DisplayOrder = order;
    }

    /// <summary>Makes <paramref name="lines"/> match <paramref name="wanted"/>, keeping lines that are only changed.</summary>
    internal static void Sync<T>(List<T> lines, IEnumerable<PackageLineData> wanted, Func<T> create) where T : PackageLine
    {
        var data = wanted.ToList();
        if (data.Count > 60) throw new DomainException("A package can have up to 60 items.");
        var kept = new HashSet<Guid>();
        for (var i = 0; i < data.Count; i++)
        {
            var line = lines.FirstOrDefault(l => l.Id == data[i].Id && !kept.Contains(l.Id));
            if (line is null) lines.Add(line = create());
            line.Set(data[i], i);
            kept.Add(line.Id);
        }
        lines.RemoveAll(l => !kept.Contains(l.Id));
    }
}

/// <summary>An item of a package in the catalogue.</summary>
public class PackageItem : PackageLine
{
    public Guid PackageId { get; private set; }

    private PackageItem() { }
    internal PackageItem(Guid packageId) => PackageId = packageId;
}
