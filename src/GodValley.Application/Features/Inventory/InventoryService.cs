using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
using GodValley.Domain.Common;
using GodValley.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Inventory;

public sealed record StockRowDto(Guid Id, string Code, string Name, string? Category, string Unit, decimal QuantityOnHand, decimal ReorderLevel,
    decimal LastUnitPrice, bool IsLowStock, DateOnly? NearestExpiry, Guid? BranchId = null, string? BranchName = null);

public sealed record StockTransactionRowDto(Guid Id, DateOnly Date, string ItemCode, string ItemName, StockTransactionType Type, decimal Quantity,
    string Unit, decimal UnitPrice, decimal Total, string? Vendor, string? LotNumber, DateOnly? ExpiryDate, string? Note, string? BranchName = null);

public class StockMovementInput
{
    [Required] public Guid ItemId { get; set; }
    [Range(0.001, 1_000_000)] public decimal Quantity { get; set; } = 1;
    [Range(0, 10_000_000)] public decimal UnitPrice { get; set; }
    public Guid? VendorId { get; set; }
    public string? LotNumber { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public string? Note { get; set; }
}

public class InventoryService(IAppDbContext db, BranchService branches)
{
    public async Task<IReadOnlyList<StockRowDto>> ListStockAsync(string? search, bool lowOnly, Guid? branchId = null, CancellationToken ct = default)
    {
        var q = db.InventoryItems.AsNoTracking().Include(i => i.Unit).AsQueryable();
        if (branchId is not null) q = q.Where(i => i.BranchId == branchId);
        var names = await branches.NamesAsync(ct);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(i => i.Name.ToLower().Contains(s) || i.Code.ToLower().Contains(s) || (i.Category != null && i.Category.ToLower().Contains(s)));
        }
        var items = await q.OrderBy(i => i.Name).Select(i => new
        {
            Item = i, Unit = i.Unit!.Symbol,
            Expiry = i.Transactions.Where(t => t.Type == StockTransactionType.Purchase && t.ExpiryDate != null).Min(t => t.ExpiryDate),
        }).ToListAsync(ct);
        var rows = items.Select(x => new StockRowDto(x.Item.Id, x.Item.Code, x.Item.Name, x.Item.Category, x.Unit, x.Item.QuantityOnHand,
            x.Item.ReorderLevel, x.Item.LastUnitPrice, x.Item.IsLowStock, x.Expiry, x.Item.BranchId,
            x.Item.BranchId is { } b ? names.GetValueOrDefault(b) : null)).ToList();
        return lowOnly ? rows.Where(r => r.IsLowStock).ToList() : rows;
    }

    public async Task<PagedResult<StockTransactionRowDto>> ListTransactionsAsync(StockTransactionType? type, string? search, int page, int pageSize,
        Guid? branchId = null, CancellationToken ct = default)
    {
        var names = await branches.NamesAsync(ct);
        var vendors = await db.Vendors.AsNoTracking().ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        var q = db.InventoryItems.AsNoTracking().SelectMany(i => i.Transactions.Select(t => new { t, i.Code, i.Name, i.BranchId, Unit = i.Unit!.Symbol }));
        if (branchId is not null) q = q.Where(x => x.BranchId == branchId);
        if (type is not null) q = q.Where(x => x.t.Type == type);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(x => x.Name.ToLower().Contains(s) || x.Code.ToLower().Contains(s) || (x.t.LotNumber != null && x.t.LotNumber.ToLower().Contains(s)));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.t.Date).ThenByDescending(x => x.t.Id).Page(page, pageSize).ToListAsync(ct);
        return new PagedResult<StockTransactionRowDto>(rows.Select(x => new StockTransactionRowDto(x.t.Id, x.t.Date, x.Code, x.Name, x.t.Type,
            x.t.Quantity, x.Unit, x.t.UnitPrice, x.t.Total, x.t.VendorId is { } v && vendors.TryGetValue(v, out var vn) ? vn : null,
            x.t.LotNumber, x.t.ExpiryDate, x.t.Note, x.BranchId is { } b ? names.GetValueOrDefault(b) : null)).ToList(), total, page, pageSize);
    }

    public async Task SaveItemAsync(Guid? id, string code, string name, Guid unitId, decimal reorderLevel, string? category, Guid? branchId = null,
        CancellationToken ct = default)
    {
        branchId = await branches.RequireAsync(branchId, "the item", ct);
        if (await db.InventoryItems.AnyAsync(i => i.Code == code.Trim().ToUpper() && i.BranchId == branchId && i.Id != id, ct)) throw new DomainException($"Code {code} is already used.");
        InventoryItem item;
        if (id is null) db.InventoryItems.Add(item = new InventoryItem(code, name, unitId, reorderLevel, category));
        else (item = await db.InventoryItems.FirstAsync(i => i.Id == id, ct)).Update(name, unitId, reorderLevel, category);
        item.SetBranch(branchId);
        await db.SaveChangesAsync(ct);
    }

    public Task<InventoryItem?> GetItemAsync(Guid id, CancellationToken ct = default) => db.InventoryItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct);

    public async Task PurchaseAsync(StockMovementInput input, CancellationToken ct = default)
    {
        var item = await db.InventoryItems.FirstOrDefaultAsync(i => i.Id == input.ItemId, ct) ?? throw new NotFoundException("Item");
        item.Purchase(input.Quantity, input.UnitPrice, input.VendorId, input.LotNumber, input.ExpiryDate, input.Date, input.Note);
        await db.SaveChangesAsync(ct);
    }

    public async Task UseAsync(StockMovementInput input, CancellationToken ct = default)
    {
        var item = await db.InventoryItems.FirstOrDefaultAsync(i => i.Id == input.ItemId, ct) ?? throw new NotFoundException("Item");
        item.Use(input.Quantity, input.Date, input.Note);
        await db.SaveChangesAsync(ct);
    }

    public Task<List<UnitOfMeasure>> ListUnitsAsync(CancellationToken ct = default) => db.Units.AsNoTracking().OrderBy(u => u.Title).ToListAsync(ct);

    public async Task SaveUnitAsync(Guid? id, string title, string symbol, CancellationToken ct = default)
    {
        if (id is null) db.Units.Add(new UnitOfMeasure(title, symbol));
        else (await db.Units.FirstAsync(u => u.Id == id, ct)).Update(title, symbol);
        await db.SaveChangesAsync(ct);
    }

    public Task<List<Vendor>> ListVendorsAsync(CancellationToken ct = default) => db.Vendors.AsNoTracking().OrderBy(v => v.Name).ToListAsync(ct);

    public async Task SaveVendorAsync(Guid? id, string name, string? contactPerson, string? phone, string? email, string? address, string? pan,
        bool isActive, CancellationToken ct = default)
    {
        Vendor vendor;
        if (id is null) { vendor = new Vendor(name); db.Vendors.Add(vendor); }
        else vendor = await db.Vendors.FirstAsync(v => v.Id == id, ct);
        vendor.Update(name, contactPerson, phone, email, address, pan, isActive);
        await db.SaveChangesAsync(ct);
    }
}
