using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
using GodValley.Domain.Common;
using GodValley.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Inventory;

public sealed record StockRowDto(Guid Id, string Code, string Name, string? Category, string Unit, decimal QuantityOnHand,
    decimal LastUnitPrice, DateOnly? NearestExpiry, Guid? BranchId = null, string? BranchName = null);

/// <summary>An item to pick on a bill, request or handover.</summary>
public sealed record ItemOptionDto(Guid Id, string Code, string Name, string? Category, string Unit, decimal QuantityOnHand);

public sealed record ItemCategoryDto(Guid Id, string Name, int Items);

/// <summary>What the resort keeps in stock, and the lists used to describe it: categories, units and vendors.</summary>
public class InventoryService(IAppDbContext db, BranchService branches, ICurrentUser user)
{
    /// <summary>Held while stock is changed, so two people can't hand out the same last kilogram.</summary>
    internal const string StockLock = "inventory";
    internal const string Denied = "You don't have access to manage the inventory.";

    public async Task<IReadOnlyList<StockRowDto>> ListStockAsync(string? search, Guid? categoryId = null, Guid? branchId = null, CancellationToken ct = default)
    {
        var q = db.InventoryItems.AsNoTracking();
        if (branchId is not null) q = q.Where(i => i.BranchId == branchId);
        if (categoryId is not null) q = q.Where(i => i.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(i => i.Name.ToLower().Contains(s) || i.Code.ToLower().Contains(s) || (i.Category != null && i.Category.Name.ToLower().Contains(s)));
        }
        var names = await branches.NamesAsync(ct);
        var items = await q.OrderBy(i => i.Name).Select(i => new
        {
            Item = i, Unit = i.Unit!.Symbol, Category = (string?)i.Category!.Name,
            Expiry = i.Transactions.Where(t => t.Type == StockTransactionType.Purchase && !t.IsVoided && t.ExpiryDate != null).Min(t => t.ExpiryDate),
        }).ToListAsync(ct);
        return items.Select(x => new StockRowDto(x.Item.Id, x.Item.Code, x.Item.Name, x.Category, x.Unit, x.Item.QuantityOnHand,
            x.Item.LastUnitPrice, x.Expiry, x.Item.BranchId, x.Item.BranchId is { } b ? names.GetValueOrDefault(b) : null)).ToList();
    }

    /// <summary>Items of one branch to choose from.</summary>
    public async Task<IReadOnlyList<ItemOptionDto>> ListOptionsAsync(Guid? branchId, CancellationToken ct = default) =>
        await db.InventoryItems.AsNoTracking().Where(i => i.BranchId == branchId).OrderBy(i => i.Name)
            .Select(i => new ItemOptionDto(i.Id, i.Code, i.Name, i.Category!.Name, i.Unit!.Symbol, i.QuantityOnHand)).ToListAsync(ct);

    public async Task SaveItemAsync(Guid? id, string code, string name, Guid unitId, Guid? categoryId, Guid? branchId = null, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.InventoryManage);
        branchId = await branches.RequireAsync(branchId, "the item", ct);
        if (categoryId is not null && !await db.ItemCategories.AnyAsync(c => c.Id == categoryId, ct)) throw new NotFoundException("Category");
        if (await db.InventoryItems.AnyAsync(i => i.Code == code.Trim().ToUpper() && i.BranchId == branchId && i.Id != id, ct)) throw new DomainException($"Code {code} is already used.");
        InventoryItem item;
        if (id is null) db.InventoryItems.Add(item = new InventoryItem(code, name, unitId, categoryId));
        else
        {
            item = await db.InventoryItems.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("Item");
            if (item.BranchId != branchId && (await db.InventoryItems.AnyAsync(i => i.Id == id && i.Transactions.Any(), ct)
                                              || await db.StockRequests.AnyAsync(r => r.Lines.Any(l => l.InventoryItemId == id), ct)))
                throw new DomainException($"{item.Name} has purchases, handovers or requests at its branch, so it can't be moved. Create it at the other branch instead.");
            item.Update(name, unitId, categoryId);
        }
        item.SetBranch(branchId);
        await db.SaveChangesAsync(ct);
    }

    public Task<InventoryItem?> GetItemAsync(Guid id, CancellationToken ct = default) => db.InventoryItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct);

    // Categories are shared, so the count covers every branch.
    public async Task<IReadOnlyList<ItemCategoryDto>> ListCategoriesAsync(CancellationToken ct = default) =>
        await db.ItemCategories.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new ItemCategoryDto(c.Id, c.Name, db.InventoryItems.IgnoreQueryFilters().Count(i => i.CategoryId == c.Id))).ToListAsync(ct);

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
        if (await db.InventoryItems.IgnoreQueryFilters().AnyAsync(i => i.CategoryId == id, ct))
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

    public Task<List<Vendor>> ListVendorsAsync(CancellationToken ct = default) => db.Vendors.AsNoTracking().OrderBy(v => v.Name).ToListAsync(ct);

    public async Task SaveVendorAsync(Guid? id, string name, string? contactPerson, string? phone, string? email, string? address, string? pan,
        bool isActive, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.InventoryManage);
        Vendor vendor;
        if (id is null) { vendor = new Vendor(name); db.Vendors.Add(vendor); }
        else vendor = await db.Vendors.FirstAsync(v => v.Id == id, ct);
        vendor.Update(name, contactPerson, phone, email, address, pan, isActive);
        await db.SaveChangesAsync(ct);
    }
}
