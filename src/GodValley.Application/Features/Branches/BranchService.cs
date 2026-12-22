using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Staff;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Branches;

/// <summary>A location guests can choose on the website.</summary>
public sealed record LocationDto(Guid Id, string Name, string? Address);

/// <summary>
/// Resort branches: their contact details, and which of them guests can book at. Rooms and tables always belong to a branch
/// once there is one; while there are none, everything works as a single location.
/// </summary>
public partial class BranchService(IAppDbContext db, IClock clock, ICurrentUser user)
{
    public Task<List<Branch>> ListAsync(CancellationToken ct = default) =>
        db.Branches.AsNoTracking().OrderBy(b => b.DisplayOrder).ThenBy(b => b.Title).ToListAsync(ct);

    /// <summary>Branches shown on the website, in display order.</summary>
    public async Task<IReadOnlyList<Branch>> ListPublicAsync(CancellationToken ct = default) =>
        (await ListAsync(ct)).Where(b => b.IsPublic).ToList();

    public Task<Branch?> GetAsync(Guid id, CancellationToken ct = default) => db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct);

    /// <summary>Locations with rooms to book online. Branches without rooms, such as an office, are left out.</summary>
    public async Task<IReadOnlyList<LocationDto>> ListForRoomsAsync(CancellationToken ct = default)
    {
        var used = await db.Rooms.AsNoTracking().SelectMany(r => r.Units).Where(u => u.IsActive && u.BranchId != null)
            .Select(u => u.BranchId!.Value).Distinct().ToListAsync(ct);
        return await ToLocationsAsync(used, ct);
    }

    /// <summary>Locations with restaurant tables to reserve online.</summary>
    public async Task<IReadOnlyList<LocationDto>> ListForTablesAsync(CancellationToken ct = default)
    {
        var used = await db.DiningTables.AsNoTracking().Where(t => t.IsActive && t.BranchId != null)
            .Select(t => t.BranchId!.Value).Distinct().ToListAsync(ct);
        return await ToLocationsAsync(used, ct);
    }

    private async Task<IReadOnlyList<LocationDto>> ToLocationsAsync(List<Guid> used, CancellationToken ct) =>
        (await ListPublicAsync(ct)).Where(b => used.Contains(b.Id)).Select(b => new LocationDto(b.Id, b.Title, b.Address)).ToList();

    /// <summary>The branch for a new or edited room or table. With a single branch it is filled in; with several it must be chosen.</summary>
    public async Task<Guid?> RequireAsync(Guid? branchId, string what, CancellationToken ct = default)
    {
        if (branchId is not null)
            return await db.Branches.AnyAsync(b => b.Id == branchId, ct) ? branchId : throw new DomainException("The chosen branch no longer exists.");
        var active = await db.Branches.Where(b => b.IsActive).Select(b => b.Id).Take(2).ToListAsync(ct);
        return active.Count switch
        {
            0 => null,
            1 => active[0],
            _ => throw new DomainException($"Choose the branch {what} is in."),
        };
    }

    public async Task SaveAsync(BranchInput input, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.SettingsManage);
        var title = input.Title.Trim();
        if (await db.Branches.AnyAsync(b => b.Title.ToLower() == title.ToLower() && b.Id != input.Id, ct))
            throw new DomainException($"There is already a branch called {title}.");
        Branch branch;
        if (input.Id is null) db.Branches.Add(branch = new Branch(input.Title, input.Address, input.IsActive));
        else branch = await db.Branches.FirstOrDefaultAsync(b => b.Id == input.Id, ct) ?? throw new NotFoundException("Branch");
        branch.Update(input.Title, input.Address, input.IsActive);
        branch.UpdateContact(input.Phones, Email(input.InfoEmail), Email(input.ReservationEmail), MapUrl(input.MapEmbedUrl));
        branch.SetWebsite(input.ShowOnWebsite, input.DisplayOrder);
        if (branch.IsActive) await PlaceUnassignedAsync(branch, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>What was set up before the resort had a branch belongs to its first one.</summary>
    private async Task PlaceUnassignedAsync(Branch branch, CancellationToken ct)
    {
        foreach (var type in await db.Rooms.Include(r => r.Units).Where(r => r.Units.Any(u => u.BranchId == null)).ToListAsync(ct))
            type.PlaceUnassignedUnits(branch.Id);
        foreach (var table in await db.DiningTables.Where(t => t.BranchId == null).ToListAsync(ct)) table.SetBranch(branch.Id);
        foreach (var booking in await db.Bookings.Where(b => b.BranchId == null && (b.Status == BookingStatus.Pending
                     || b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.CheckedIn)).ToListAsync(ct))
            booking.SetBranch(branch.Id, branch.Title);
        var today = clock.Today;
        foreach (var r in await db.TableReservations.Where(r => r.BranchId == null && r.Date >= today
                     && (r.Status == TableReservationStatus.Pending || r.Status == TableReservationStatus.Confirmed)).ToListAsync(ct))
            r.SetBranch(branch.Id, branch.Title);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.SettingsManage);
        if (await db.StaffMembers.AnyAsync(s => s.BranchId == id, ct)) throw new DomainException("Staff are assigned to this branch.");
        if (await db.Rooms.AnyAsync(r => r.Units.Any(u => u.BranchId == id), ct) || await db.DiningTables.AnyAsync(t => t.BranchId == id, ct))
            throw new DomainException("This branch has rooms or tables. Move or delete them first, or make the branch inactive.");
        var b = await db.Branches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return;
        db.Branches.Remove(b);
        await db.SaveChangesAsync(ct);
    }

    private const string Denied = "You don't have access to change branches.";

    private static string? Email(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return new EmailAddressAttribute().IsValid(value.Trim()) ? value.Trim() : throw new DomainException($"{value.Trim()} is not a valid email address.");
    }

    /// <summary>Accepts the link itself or the whole &lt;iframe&gt; code that Google Maps offers to copy.</summary>
    public static string? MapUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var src = IframeSrc().Match(value);
        return src.Success ? System.Net.WebUtility.HtmlDecode(src.Groups[1].Value) : value.Trim();
    }

    [GeneratedRegex("""<iframe[^>]*\ssrc=["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex IframeSrc();
}

public class BranchInput
{
    public Guid? Id { get; set; }
    public string Title { get; set; } = "";
    public string? Address { get; set; }
    public string? Phones { get; set; }
    public string? InfoEmail { get; set; }
    public string? ReservationEmail { get; set; }
    public string? MapEmbedUrl { get; set; }
    public bool IsActive { get; set; } = true;
    public bool ShowOnWebsite { get; set; } = true;
    public int DisplayOrder { get; set; }

    public static BranchInput From(Branch b) => new()
    {
        Id = b.Id, Title = b.Title, Address = b.Address, Phones = b.Phones, InfoEmail = b.InfoEmail, ReservationEmail = b.ReservationEmail,
        MapEmbedUrl = b.MapEmbedUrl, IsActive = b.IsActive, ShowOnWebsite = b.ShowOnWebsite, DisplayOrder = b.DisplayOrder,
    };
}
