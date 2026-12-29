using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
using GodValley.Domain.Common;
using GodValley.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Inventory;

public sealed record StockRowDto(Guid Id, string Code, string Name, string? Category, string Unit, decimal QuantityOnHand,
    decimal LastUnitPrice, DateOnly? NearestExpiry, Guid? BranchId = null, string? BranchName = null);

/// <summary>An item heading. <paramref name="InUse"/>: some branch bought or requested it.</summary>
public sealed record ItemRowDto(Guid Id, string Code, string Name, Guid? CategoryId, string? Category, Guid UnitId, string Unit, bool InUse);

/// <summary>An item to pick on a bill, request or handover.</summary>
public sealed record ItemOptionDto(Guid Id, string Code, string Name, string? Category, string Unit, decimal QuantityOnHand);

public sealed record ItemCategoryDto(Guid Id, string Name, int Items);

/// <summary>What the resort keeps in stock, and the lists used to describe it: categories, units and vendors.</summary>
public class InventoryService(IAppDbContext db, BranchService branches, ICurrentUser user)
{
    /// <summary>Held while stock is changed, so two people can't hand out the same last kilogram.</summary>
    internal const string StockLock = "inventory";
    internal const string Denied = "You don't have access to manage the inventory.";

    /// <summary>What each branch has. An item shows here from its first purchase on.</summary>
    public async Task<IReadOnlyList<StockRowDto>> ListStockAsync(string? search, Guid? categoryId = null, Guid? branchId = null, CancellationToken ct = default)
    {
        var q = db.ItemStocks.AsNoTracking();
        if (branchId is not null) q = q.Where(x => x.BranchId == branchId);
        if (categoryId is not null) q = q.Where(x => x.Item!.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(x => x.Item!.Name.ToLower().Contains(s) || x.Item.Code.ToLower().Contains(s)
                || (x.Item.Category != null && x.Item.Category.Name.ToLower().Contains(s)));
        }
        var names = await branches.NamesAsync(ct);
        var rows = await q.OrderBy(x => x.Item!.Name).ThenBy(x => x.BranchId).Select(x => new
        {
            Stock = x, x.Item!.Code, x.Item.Name, Unit = x.Item.Unit!.Symbol, Category = (string?)x.Item.Category!.Name,
            Expiry = x.Transactions.Where(t => t.Type == StockTransactionType.Purchase && !t.IsVoided && t.ExpiryDate != null).Min(t => t.ExpiryDate),
        }).ToListAsync(ct);
        return rows.Select(x => new StockRowDto(x.Stock.Id, x.Code, x.Name, x.Category, x.Unit, x.Stock.QuantityOnHand,
            x.Stock.LastUnitPrice, x.Expiry, x.Stock.BranchId, x.Stock.BranchId is { } b ? names.GetValueOrDefault(b) : null)).ToList();
    }

    /// <summary>The item headings all branches share.</summary>
    public async Task<IReadOnlyList<ItemRowDto>> ListItemsAsync(string? search, Guid? categoryId = null, CancellationToken ct = default)
    {
        var q = db.InventoryItems.AsNoTracking();
        if (categoryId is not null) q = q.Where(i => i.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(i => i.Name.ToLower().Contains(s) || i.Code.ToLower().Contains(s) || (i.Category != null && i.Category.Name.ToLower().Contains(s)));
        }
        return await q.OrderBy(i => i.Name).ThenBy(i => i.Code).Select(i => new ItemRowDto(i.Id, i.Code, i.Name, i.CategoryId, i.Category!.Name, i.UnitId, i.Unit!.Symbol,
            db.ItemStocks.IgnoreQueryFilters().Any(x => x.ItemId == i.Id) || db.StockRequests.IgnoreQueryFilters().Any(r => r.Lines.Any(l => l.InventoryItemId == i.Id))))
            .ToListAsync(ct);
    }

    /// <summary>All items to choose from, with what the branch has of each.</summary>
    public async Task<IReadOnlyList<ItemOptionDto>> ListOptionsAsync(Guid? branchId, CancellationToken ct = default) =>
        await db.InventoryItems.AsNoTracking().OrderBy(i => i.Name)
            .Select(i => new ItemOptionDto(i.Id, i.Code, i.Name, i.Category!.Name, i.Unit!.Symbol,
                db.ItemStocks.Where(x => x.ItemId == i.Id && x.BranchId == branchId).Select(x => x.QuantityOnHand).FirstOrDefault())).ToListAsync(ct);

    public async Task SaveItemAsync(Guid? id, string code, string name, Guid unitId, Guid? categoryId, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.InventoryManage);
        if (categoryId is not null && !await db.ItemCategories.AnyAsync(c => c.Id == categoryId, ct)) throw new NotFoundException("Category");
        var item = id is null ? null : await db.InventoryItems.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("Item");
        var trimmed = (name ?? "").Trim();
        // One heading serves every branch, so nobody should have to choose between two of the same name.
        if (!string.Equals(item?.Name, trimmed, StringComparison.OrdinalIgnoreCase)
            && await db.InventoryItems.FirstOrDefaultAsync(i => i.Name.ToLower() == trimmed.ToLower() && i.Id != id, ct) is { } same)
            throw new DomainException($"{same.Name} is already an item ({same.Code}). Items are shared by all branches.");
        if (item is null)
        {
            if (await db.InventoryItems.AnyAsync(i => i.Code == code.Trim().ToUpper(), ct)) throw new DomainException($"Code {code} is already used.");
            db.InventoryItems.Add(new InventoryItem(code, trimmed, unitId, categoryId));
        }
        else item.Update(trimmed, unitId, categoryId);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteItemAsync(Guid id, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.InventoryManage);
        if (await db.ItemStocks.IgnoreQueryFilters().AnyAsync(x => x.ItemId == id, ct)
            || await db.StockRequests.IgnoreQueryFilters().AnyAsync(r => r.Lines.Any(l => l.InventoryItemId == id), ct))
            throw new DomainException("This item has been purchased or requested, so it can't be deleted.");
        if (await db.InventoryItems.FirstOrDefaultAsync(i => i.Id == id, ct) is not { } item) return;
        db.InventoryItems.Remove(item);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ItemCategoryDto>> ListCategoriesAsync(CancellationToken ct = default) =>
        await db.ItemCategories.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new ItemCategoryDto(c.Id, c.Name, db.InventoryItems.Count(i => i.CategoryId == c.Id))).ToListAsync(ct);

    public async Task SaveCategoryAsync(Guid? id, string name, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.InventoryManage);
        var trimmed = (name ?? "").Trim();
        if (await db.ItemCategories.AnyAsync(c => c.Name.ToLower() == trimmed.ToLower() && c.Id != id, ct))
            throw new DomainException($"There is already a category called {trimmed}.");
        if (id is null) db.ItemCategories.Add(new ItemCategory(trimmed));
        else (await db.ItemCategories.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Category")).Rename(trimmed);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteCategoryAsync(Guid id, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.InventoryManage);
        if (await db.InventoryItems.AnyAsync(i => i.CategoryId == id, ct))
            throw new DomainException("Items use this category. Give them another category first.");
        if (await db.ItemCategories.FirstOrDefaultAsync(c => c.Id == id, ct) is not { } category) return;
        db.ItemCategories.Remove(category);
        await db.SaveChangesAsync(ct);
    }

    public Task<List<UnitOfMeasure>> ListUnitsAsync(CancellationToken ct = default) => db.Units.AsNoTracking().OrderBy(u => u.Title).ToListAsync(ct);

    public async Task SaveUnitAsync(Guid? id, string title, string symbol, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.InventoryManage);
        if (id is null) db.Units.Add(new UnitOfMeasure(title, symbol));
        else (await db.Units.FirstAsync(u => u.Id == id, ct)).Update(title, symbol);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The vendors the person may see; with a branch, those that serve it.</summary>
    public Task<List<Vendor>> ListVendorsAsync(Guid? branchId = null, CancellationToken ct = default) =>
        db.Vendors.AsNoTracking().Where(v => branchId == null || v.BranchId == null || v.BranchId == branchId).OrderBy(v => v.Name).ToListAsync(ct);

    public async Task SaveVendorAsync(VendorInput input, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.InventoryManage);
        var vendor = input.Id is null ? new Vendor(input.Name) : await db.Vendors.FirstOrDefaultAsync(v => v.Id == input.Id, ct) ?? throw new NotFoundException("Vendor");
        // Staff add vendors for their own branch. Which branch a vendor serves is changed only by the administrator.
        if (!user.IsBranchLimited)
        {
            if (input.BranchId is not null && await db.PurchaseBills.AnyAsync(b => b.VendorId == input.Id && b.BranchId != input.BranchId, ct))
                throw new DomainException($"{vendor.Name} has bills at another branch, so it has to stay available to all branches.");
            vendor.SetBranch(input.BranchId);
        }
        else if (input.Id is null) vendor.SetBranch(user.BranchId ?? throw new DomainException(BranchService.NoBranch));
        vendor.Update(input.Name, input.ContactPerson, input.Phone, input.Email, input.Address, input.PanVatNumber, input.Registration, input.IsActive);
        if (input.Id is null) db.Vendors.Add(vendor);
        await db.SaveChangesAsync(ct);
    }
}

public class VendorInput
{
    public Guid? Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Empty for all branches.</summary>
    public Guid? BranchId { get; set; }
    public string? ContactPerson { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public VendorRegistration Registration { get; set; }
    public string? PanVatNumber { get; set; }
    public bool IsActive { get; set; } = true;

    public static VendorInput From(Vendor v) => new()
    {
        Id = v.Id, Name = v.Name, BranchId = v.BranchId, ContactPerson = v.ContactPerson, Phone = v.Phone, Email = v.Email, Address = v.Address,
        Registration = v.Registration, PanVatNumber = v.PanVatNumber, IsActive = v.IsActive,
    };
}
