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

        package.Update(input.Title, input.Subtitle, input.Category, input.Description, input.RatePerPerson, input.DurationDays, input.DurationNights);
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
            Id = p.Id, Code = p.Code, Title = p.Title, Subtitle = p.Subtitle, Category = p.Category, Description = p.Description,
            RatePerPerson = p.RatePerPerson, DurationDays = p.DurationDays, DurationNights = p.DurationNights,
            Inclusions = string.Join(Environment.NewLine, p.Inclusions), Images = p.Images.ToList(), IsActive = p.IsActive, DisplayOrder = p.DisplayOrder,
        };
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Bookings.AnyAsync(b => b.PackageId == id, ct))
            throw new DomainException("This package has bookings. Mark it inactive instead of deleting it.");
        var p = await db.Packages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return;
        db.Packages.Remove(p);
        await db.SaveChangesAsync(ct);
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
        service.Update(input.Title, input.Category, input.Description, input.Rate, input.PricingUnit, input.IsActive, input.IsBestseller);
        service.SetImage(input.Image);
        await db.SaveChangesAsync(ct);
    }

    public static AdditionalServiceInput ToInput(AdditionalService s) => new()
    {
        Id = s.Id, Code = s.Code, Title = s.Title, Category = s.Category, Description = s.Description, Rate = s.Rate,
        PricingUnit = s.PricingUnit, IsActive = s.IsActive, IsBestseller = s.IsBestseller, Image = s.Image,
    };
}

public class PackageInput
{
    public Guid? Id { get; set; }
    [Required, StringLength(20)] public string Code { get; set; } = "";
    [Required, StringLength(150)] public string Title { get; set; } = "";
    [StringLength(200)] public string? Subtitle { get; set; }
    [StringLength(100)] public string? Category { get; set; }
    public string? Description { get; set; }
    [Range(1, 10_000_000)] public decimal RatePerPerson { get; set; } = 5000;
    [Range(1, 60)] public int DurationDays { get; set; } = 2;
    [Range(0, 60)] public int DurationNights { get; set; } = 1;
    /// <summary>One inclusion per line.</summary>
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
    public string? Category { get; set; }
    public string? Description { get; set; }
    [Range(0, 10_000_000)] public decimal Rate { get; set; }
    public ServicePricingUnit PricingUnit { get; set; } = ServicePricingUnit.PerGuest;
    public bool IsActive { get; set; } = true;
    public bool IsBestseller { get; set; }
    public string? Image { get; set; }
}
