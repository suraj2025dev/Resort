using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Rooms;
using GodValley.Domain.Common;
using GodValley.Domain.Packages;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Packages;

public class PackageService(IAppDbContext db)
{
    public Task<List<Package>> ListAsync(bool activeOnly, CancellationToken ct = default) =>
        db.Packages.AsNoTracking().Where(p => !activeOnly || p.IsActive).OrderBy(p => p.DisplayOrder).ThenBy(p => p.Title).ToListAsync(ct);

    public Task<Package?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);

    public async Task<Guid> SaveAsync(PackageInput input, CancellationToken ct = default)
    {
        if (await db.Packages.AnyAsync(p => p.Code == input.Code.Trim().ToUpper() && p.Id != input.Id, ct))
            throw new DomainException($"Package code {input.Code} is already used.");
        Package package;
        if (input.Id is null)
        {
            package = new Package(input.Code, input.Title, input.RatePerPerson, input.DurationDays, input.DurationNights);
            db.Packages.Add(package);
        }
        else package = await db.Packages.FirstOrDefaultAsync(p => p.Id == input.Id, ct) ?? throw new NotFoundException("Package");

        package.Update(input.Title, input.Subtitle, input.Description, input.RatePerPerson, input.DurationDays, input.DurationNights);
        package.SetItems(input.Items.Select(i => i.ToData()), input.PricedForGuests);
        package.SetInclusions(RoomService.SplitLines(input.Inclusions));
        package.SetImages(input.Images);
        package.SetVisibility(input.IsActive, input.DisplayOrder);
        await db.SaveChangesAsync(ct);
        return package.Id;
    }

    public async Task<PackageInput> GetInputAsync(Guid id, CancellationToken ct = default)
    {
        var p = await db.Packages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Package");
        return new PackageInput
        {
            Id = p.Id, Code = p.Code, Title = p.Title, Subtitle = p.Subtitle, Description = p.Description,
            RatePerPerson = p.RatePerPerson, PricedForGuests = p.PricedForGuests, Items = PackageLineInput.From(p.Items, keepIds: true), DurationDays = p.DurationDays, DurationNights = p.DurationNights,
            Inclusions = string.Join(Environment.NewLine, p.Inclusions), Images = p.Images.ToList(), IsActive = p.IsActive, DisplayOrder = p.DisplayOrder,
        };
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Bookings.IgnoreQueryFilters().AnyAsync(b => b.PackageId == id, ct))
            throw new DomainException("This package has bookings. Mark it inactive instead of deleting it.");
        var p = await db.Packages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return;
        db.Packages.Remove(p);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Room types and services that can go into a package, with their usual price as a starting point. The usual price of a
    /// room type is that of its cheapest room.
    /// </summary>
    public async Task<IReadOnlyList<PackageChoiceDto>> ListChoicesAsync(CancellationToken ct = default)
    {
        var rooms = RoomOffer.From(await db.Rooms.AsNoTracking().Include(r => r.Units).ToListAsync(ct))
            .GroupBy(o => o.Type.Id)
            .Select(g => new PackageChoiceDto(PackageItemKind.Room, g.Key, g.First().Type.Name, g.Min(o => o.Units[0].RatePerNight), PackagePriceUnit.PerNight))
            .OrderBy(c => c.Title);
        var services = (await ListServicesAsync(activeOnly: true, ct))
            .Select(s => new PackageChoiceDto(PackageItemKind.Service, s.Id, s.Title, s.Rate, s.PricingUnit switch
            {
                ServicePricingUnit.PerGuest => PackagePriceUnit.PerGuest,
                ServicePricingUnit.PerGuestPerNight => PackagePriceUnit.PerGuestPerNight,
                _ => PackagePriceUnit.Once,
            }));
        return [.. rooms, .. services];
    }

    public Task<List<AdditionalService>> ListServicesAsync(bool activeOnly, CancellationToken ct = default) =>
        db.AdditionalServices.AsNoTracking().Where(s => !activeOnly || s.IsActive).OrderByDescending(s => s.IsBestseller).ThenBy(s => s.Title).ToListAsync(ct);

    public async Task SaveServiceAsync(AdditionalServiceInput input, CancellationToken ct = default)
    {
        if (await db.AdditionalServices.AnyAsync(s => s.Code == input.Code.Trim().ToUpper() && s.Id != input.Id, ct))
            throw new DomainException($"Service code {input.Code} is already used.");
        AdditionalService service;
        if (input.Id is null)
        {
            service = new AdditionalService(input.Code, input.Title, input.Rate, input.PricingUnit);
            db.AdditionalServices.Add(service);
        }
        else service = await db.AdditionalServices.FirstOrDefaultAsync(s => s.Id == input.Id, ct) ?? throw new NotFoundException("Service");
        service.Update(input.Title, input.Description, input.Rate, input.PricingUnit, input.IsActive, input.IsBestseller);
        service.SetImage(input.Image);
        service.SetCreatesTask(input.CreatesTask);
        await db.SaveChangesAsync(ct);
    }

    public static AdditionalServiceInput ToInput(AdditionalService s) => new()
    {
        Id = s.Id, Code = s.Code, Title = s.Title, Description = s.Description, Rate = s.Rate,
        PricingUnit = s.PricingUnit, IsActive = s.IsActive, IsBestseller = s.IsBestseller, Image = s.Image, CreatesTask = s.CreatesTask,
    };
}

/// <summary>A room type or service offered when building a package. The usual price only fills in a new line.</summary>
public sealed record PackageChoiceDto(PackageItemKind Kind, Guid SourceId, string Title, decimal UsualPrice, PackagePriceUnit Unit);

/// <summary>One line in the package editors.</summary>
public class PackageLineInput
{
    public Guid? Id { get; set; }
    public PackageItemKind Kind { get; set; }
    public Guid? SourceId { get; set; }
    public string Title { get; set; } = "";
    public int Quantity { get; set; } = 1;
    public decimal Price { get; set; }
    public PackagePriceUnit Unit { get; set; }
    /// <summary>Guests for the rooms that this line adds to an existing booking.</summary>
    public int Adults { get; set; } = 2;
    public int Children { get; set; }

    public PackageLineData ToData() => new(Id, Kind, SourceId, Title, Quantity, Price, Unit);

    public decimal Total(int guests, int nights) => PackageLine.LineTotal(Quantity, Price, Unit, guests, nights);

    /// <param name="lines">The lines to copy.</param>
    /// <param name="keepIds">True to change these lines, false to start a new package from them.</param>
    public static List<PackageLineInput> From(IEnumerable<PackageLine> lines, bool keepIds) => lines.OrderBy(l => l.DisplayOrder)
        .Select(l => new PackageLineInput
        {
            Id = keepIds ? l.Id : null, Kind = l.Kind, SourceId = l.SourceId, Title = l.Title, Quantity = l.Quantity, Price = l.Price, Unit = l.Unit,
        }).ToList();
}

public class PackageInput
{
    public Guid? Id { get; set; }
    [Required, StringLength(20)] public string Code { get; set; } = "";
    [Required, StringLength(150)] public string Title { get; set; } = "";
    [StringLength(200)] public string? Subtitle { get; set; }
    public string? Description { get; set; }
    /// <summary>Base price per person, on top of the prices of the items.</summary>
    [Range(0, 10_000_000)] public decimal RatePerPerson { get; set; }
    [Range(1, 100)] public int PricedForGuests { get; set; } = 2;
    public List<PackageLineInput> Items { get; set; } = [];
    [Range(1, 60)] public int DurationDays { get; set; } = 2;
    [Range(0, 60)] public int DurationNights { get; set; } = 1;
    /// <summary>Other things the package includes, one per line. They have no price of their own.</summary>
    public string? Inclusions { get; set; }
    public List<string> Images { get; set; } = [];
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
}

public class AdditionalServiceInput
{
    public Guid? Id { get; set; }
    [Required, StringLength(20)] public string Code { get; set; } = "";
    [Required, StringLength(150)] public string Title { get; set; } = "";
    public string? Description { get; set; }
    [Range(0, 10_000_000)] public decimal Rate { get; set; }
    public ServicePricingUnit PricingUnit { get; set; } = ServicePricingUnit.PerGuest;
    public bool IsActive { get; set; } = true;
    public bool IsBestseller { get; set; }
    public bool CreatesTask { get; set; }
    public string? Image { get; set; }
}
