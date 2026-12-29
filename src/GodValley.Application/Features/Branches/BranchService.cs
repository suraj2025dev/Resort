using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Common;
using GodValley.Domain.Staff;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Branches;

/// <summary>A location guests can choose on the website.</summary>
public sealed record LocationDto(Guid Id, string Name, string? Address);

/// <summary>
/// Resort branches: their contact details, and which of them guests can book at. Rooms and tables always belong to a branch
/// once there is one; while there are none, everything works as a single location.
/// </summary>
public class BranchService(IAppDbContext db, ICurrentUser user, IStaffBranches staffBranches)
{
    public Task<List<Branch>> ListAsync(CancellationToken ct = default) =>
        db.Branches.AsNoTracking().OrderBy(b => b.DisplayOrder).ThenBy(b => b.Title).ToListAsync(ct);

    /// <summary>Branches the signed-in person may work in: their own, or all of them for the administrator.</summary>
    public async Task<List<Branch>> ListMineAsync(CancellationToken ct = default) =>
        (await ListAsync(ct)).Where(b => !user.IsBranchLimited || b.Id == user.BranchId).ToList();

    public Task<Dictionary<Guid, string>> NamesAsync(CancellationToken ct = default) =>
        db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Title, ct);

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

    /// <summary>The branch for a new or edited record, such as a room. Staff can only use their own. For the administrator, a single branch is filled in; with several it must be chosen.</summary>
    public async Task<Guid?> RequireAsync(Guid? branchId, string what, CancellationToken ct = default)
    {
        if (user.IsBranchLimited)
        {
            if (user.BranchId is not { } own) throw new DomainException(NoBranch);
            return branchId is null || branchId == own ? own : throw new DomainException(OtherBranch);
        }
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
        if (user.IsBranchLimited && (input.Id is null || input.Id != user.BranchId))
            throw new DomainException("Only the administrator can add branches or change other branches.");
        var title = input.Title.Trim();
        if (await db.Branches.AnyAsync(b => b.Title.ToLower() == title.ToLower() && b.Id != input.Id, ct))
            throw new DomainException($"There is already a branch called {title}.");
        Branch branch;
        if (input.Id is null) db.Branches.Add(branch = new Branch(input.Title, input.Address, input.IsActive));
        else branch = await db.Branches.FirstOrDefaultAsync(b => b.Id == input.Id, ct) ?? throw new NotFoundException("Branch");
        branch.Update(input.Title, input.Address, input.IsActive);
        branch.UpdateContact(input.Phones, Email(input.InfoEmail), Email(input.ReservationEmail), MapLink.Parse(input.Map), input.ShowMap);
        branch.SetWebsite(input.ShowOnWebsite, input.DisplayOrder);
        await db.RunExclusiveAsync("branches", async () =>
        {
            var first = branch.IsActive && !await db.Branches.AnyAsync(b => b.IsActive && b.Id != branch.Id, ct);
            await db.SaveChangesAsync(ct);
            if (first) await PlaceUnassignedAsync(branch, ct);
            return true;
        }, ct);
        await staffBranches.ReloadAsync(ct);
    }

    /// <summary>Everything from before the resort had an active branch belongs to its first one, so its staff keep seeing it.</summary>
    private async Task PlaceUnassignedAsync(Branch branch, CancellationToken ct)
    {
        foreach (var type in await db.Rooms.Include(r => r.Units).Where(r => r.Units.Any(u => u.BranchId == null)).ToListAsync(ct))
            type.PlaceUnassignedUnits(branch.Id);
        foreach (var table in await db.DiningTables.Where(t => t.BranchId == null).ToListAsync(ct)) table.SetBranch(branch.Id);
        await db.SaveChangesAsync(ct);

        // Set directly: these can be years of records, and nobody edited them.
        var (id, name) = ((Guid?)branch.Id, branch.Title);
        await db.Bookings.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id).SetProperty(x => x.BranchName, name), ct);
        await db.TableReservations.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id).SetProperty(x => x.BranchName, name), ct);
        await db.FoodOrders.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id).SetProperty(x => x.BranchName, name), ct);
        await db.Invoices.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id).SetProperty(x => x.BranchName, name), ct);
        await db.StaffMembers.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id), ct);
        await db.WorkTasks.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id), ct);
        await db.ItemStocks.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id), ct);
        await db.PurchaseBills.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id), ct);
        await db.StockRequests.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id), ct);
        await db.StockHandovers.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id), ct);
        await db.ActivityLog.Where(x => x.BranchId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.BranchId, id), ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.SettingsManage);
        if (user.IsBranchLimited) throw new DomainException("Only the administrator can delete branches.");
        if (await db.StaffMembers.AnyAsync(s => s.BranchId == id, ct)) throw new DomainException("Staff are assigned to this branch.");
        if (await db.Rooms.AnyAsync(r => r.Units.Any(u => u.BranchId == id), ct) || await db.DiningTables.AnyAsync(t => t.BranchId == id, ct))
            throw new DomainException("This branch has rooms or tables. Move or delete them first, or make the branch inactive.");
        if (await db.Bookings.AnyAsync(x => x.BranchId == id, ct) || await db.TableReservations.AnyAsync(x => x.BranchId == id, ct)
            || await db.FoodOrders.AnyAsync(x => x.BranchId == id, ct) || await db.Invoices.AnyAsync(x => x.BranchId == id, ct)
            || await db.ItemStocks.AnyAsync(x => x.BranchId == id, ct)
            || await db.PurchaseBills.AnyAsync(x => x.BranchId == id, ct) || await db.StockRequests.AnyAsync(x => x.BranchId == id, ct)
            || await db.Vendors.AnyAsync(x => x.BranchId == id, ct))
            throw new DomainException("This branch has bookings, orders, bills, stock or vendors. Make it inactive instead, so its records are kept.");
        var b = await db.Branches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return;
        db.Branches.Remove(b);
        await db.SaveChangesAsync(ct);
        await staffBranches.ReloadAsync(ct);
    }

    private const string Denied = "You don't have access to change branches.";
    public const string OtherBranch = "You can only do this for your own branch.";
    public const string NoBranch = "Your login isn't assigned to a branch yet. Ask the administrator to choose one in your staff record.";

    private static string? Email(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return new EmailAddressAttribute().IsValid(value.Trim()) ? value.Trim() : throw new DomainException($"{value.Trim()} is not a valid email address.");
    }
}

public class BranchInput
{
    public Guid? Id { get; set; }
    public string Title { get; set; } = "";
    public string? Address { get; set; }
    public string? Phones { get; set; }
    public string? InfoEmail { get; set; }
    public string? ReservationEmail { get; set; }
    /// <summary>A place, link or embed code. Empty shows the address on the map.</summary>
    public string? Map { get; set; }
    public bool ShowMap { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public bool ShowOnWebsite { get; set; } = true;
    public int DisplayOrder { get; set; }

    public static BranchInput From(Branch b) => new()
    {
        Id = b.Id, Title = b.Title, Address = b.Address, Phones = b.Phones, InfoEmail = b.InfoEmail, ReservationEmail = b.ReservationEmail,
        Map = MapLink.ForEditing(b.MapEmbedUrl), ShowMap = b.ShowMap, IsActive = b.IsActive, ShowOnWebsite = b.ShowOnWebsite, DisplayOrder = b.DisplayOrder,
    };
}
