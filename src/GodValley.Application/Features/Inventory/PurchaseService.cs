using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
using GodValley.Application.Features.Settings;
using GodValley.Domain.Common;
using GodValley.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Inventory;

public class PurchaseBillInput
{
    public Guid? BranchId { get; set; }
    public Guid? VendorId { get; set; }
    public string? SupplierBillNumber { get; set; }
    public DateOnly BillDate { get; set; }
    public PurchaseBillType Type { get; set; }
    /// <summary>A percentage or an amount, see <see cref="DiscountInPercent"/>.</summary>
    public decimal Discount { get; set; }
    public bool DiscountInPercent { get; set; }
    /// <summary>The bill charges VAT. The rate comes from the settings, never from the person entering the bill.</summary>
    public bool IncludesVat { get; set; }
    public string? Note { get; set; }
    public List<PurchaseLineInput> Lines { get; set; } = [];

    public PurchaseTotals Totals(decimal vatRate) => PurchaseTotals.Calculate(Lines.Sum(l => l.Total), Lines.Where(l => l.HasVat).Sum(l => l.Total),
        Discount, DiscountInPercent, IncludesVat ? vatRate : null);
}

public class PurchaseLineInput
{
    public Guid ItemId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    /// <summary>Taxed, when the bill includes VAT. Untick for exempt goods.</summary>
    public bool HasVat { get; set; } = true;
    public decimal Total => StockTransaction.LineTotal(Quantity, UnitPrice);
}

public sealed record PurchaseBillFilter(string? Search = null, Guid? VendorId = null, DateOnly? From = null, DateOnly? To = null, Guid? BranchId = null,
    PurchaseBillType? Type = null);

public sealed record PurchaseBillRowDto(Guid Id, string Code, PurchaseBillType Type, DateOnly BillDate, string? Vendor, string? SupplierBillNumber, int Items,
    decimal Vat, decimal GrandTotal, PurchaseBillStatus Status, string? RecordedBy, string? BranchName);

/// <param name="Total">Sum of all bills that match, not only this page. Voided bills don't count.</param>
/// <param name="Vat">The VAT in that sum.</param>
public sealed record PurchaseBillListDto(PagedResult<PurchaseBillRowDto> Bills, decimal Total, decimal Vat);

public sealed record PurchaseBillLineDto(string ItemCode, string ItemName, string Unit, decimal Quantity, decimal UnitPrice, decimal Total,
    string? LotNumber, DateOnly? ExpiryDate, bool HasVat);

public sealed record PurchaseBillDto(PurchaseBill Bill, Vendor? Vendor, string? BranchName, IReadOnlyList<PurchaseBillLineDto> Lines);

/// <summary>Records supplier bills. Each bill brings all its items into stock at once, with a lot number per line.</summary>
public class PurchaseService(IAppDbContext db, ICodeGenerator codes, BranchService branches, SettingsService settings, ICurrentUser user, IClock clock)
{
    public async Task<PurchaseBillListDto> ListAsync(PurchaseBillFilter filter, int page, int pageSize, CancellationToken ct = default)
    {
        var q = db.PurchaseBills.AsNoTracking();
        if (filter.BranchId is not null) q = q.Where(b => b.BranchId == filter.BranchId);
        if (filter.VendorId is not null) q = q.Where(b => b.VendorId == filter.VendorId);
        if (filter.Type is not null) q = q.Where(b => b.Type == filter.Type);
        if (filter.From is not null) q = q.Where(b => b.BillDate >= filter.From);
        if (filter.To is not null) q = q.Where(b => b.BillDate <= filter.To);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim().ToLower();
            q = q.Where(b => b.Code.ToLower().Contains(s) || (b.SupplierBillNumber != null && b.SupplierBillNumber.ToLower().Contains(s))
                || db.Vendors.Any(v => v.Id == b.VendorId && v.Name.ToLower().Contains(s))
                || db.ItemStocks.Any(i => i.Transactions.Any(t => t.PurchaseBillId == b.Id
                    && (i.Item!.Name.ToLower().Contains(s) || i.Item.Code.ToLower().Contains(s) || (t.LotNumber != null && t.LotNumber.ToLower().Contains(s))))));
        }
        var count = await q.CountAsync(ct);
        var counted = q.Where(b => b.Status != PurchaseBillStatus.Void);
        var (total, vat) = (await counted.SumAsync(b => b.GrandTotal, ct), await counted.SumAsync(b => b.Vat, ct));
        var names = await branches.NamesAsync(ct);
        var rows = await q.OrderByDescending(b => b.BillDate).ThenByDescending(b => b.Code).Page(page, pageSize).Select(b => new
        {
            Bill = b, Vendor = db.Vendors.Where(v => v.Id == b.VendorId).Select(v => v.Name).FirstOrDefault(),
            Items = db.ItemStocks.SelectMany(i => i.Transactions).Count(t => t.PurchaseBillId == b.Id),
        }).ToListAsync(ct);
        return new PurchaseBillListDto(new PagedResult<PurchaseBillRowDto>(rows.Select(x => new PurchaseBillRowDto(x.Bill.Id, x.Bill.Code, x.Bill.Type, x.Bill.BillDate,
            x.Vendor, x.Bill.SupplierBillNumber, x.Items, x.Bill.Vat, x.Bill.GrandTotal, x.Bill.Status, x.Bill.RecordedByName,
            x.Bill.BranchId is { } b ? names.GetValueOrDefault(b) : null)).ToList(), count, page, pageSize), total, vat);
    }

    public async Task<PurchaseBillDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var bill = await db.PurchaseBills.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct);
        if (bill is null) return null;
        var vendor = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(v => v.Id == bill.VendorId, ct);
        var lines = await db.ItemStocks.AsNoTracking()
            .SelectMany(i => i.Transactions.Where(t => t.PurchaseBillId == id).Select(t => new { t, i.Item!.Code, i.Item.Name, Unit = i.Item.Unit!.Symbol }))
            .OrderBy(x => x.t.LotNumber).ThenBy(x => x.t.Id).ToListAsync(ct);
        return new PurchaseBillDto(bill, vendor, bill.BranchId is { } b ? (await branches.NamesAsync(ct)).GetValueOrDefault(b) : null,
            lines.Select(x => new PurchaseBillLineDto(x.Code, x.Name, x.Unit, x.t.Quantity, x.t.UnitPrice, x.t.Total, x.t.LotNumber, x.t.ExpiryDate, x.t.HasVat)).ToList());
    }

    /// <summary>The VAT rate new bills are charged with, for example 0.13 (Settings &gt; General).</summary>
    public async Task<decimal> GetVatRateAsync(CancellationToken ct = default) => (await settings.GetTaxPolicyAsync(ct)).VatRate;

    /// <returns>The code of the new record, for example PUR000012.</returns>
    public async Task<string> RecordAsync(PurchaseBillInput input, CancellationToken ct = default)
    {
        user.Demand(InventoryService.Denied, Permissions.InventoryManage);
        if (input.Lines.Count == 0) throw new DomainException("Add at least one item from the bill.");
        if (input.Lines.FindIndex(l => l.ItemId == Guid.Empty) is >= 0 and var empty) throw new DomainException($"Choose the item on line {empty + 1}, or remove the line.");
        if (input.BillDate == default) throw new DomainException("Enter the bill date.");
        if (input.BillDate > clock.Today) throw new DomainException("The bill date can't be in the future.");
        var vendor = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(v => v.Id == input.VendorId, ct) ?? throw new DomainException("Choose the vendor.");
        if (input.IncludesVat && input.Lines.All(l => !l.HasVat)) throw new DomainException("Tick VAT on the items that are taxed, or take the VAT off the bill.");
        var vatRate = await GetVatRateAsync(ct);
        var branchId = await branches.RequireAsync(input.BranchId, "the bill", ct);

        return await db.RunExclusiveAsync(InventoryService.StockLock, async () =>
        {
            await EnsureNotRecordedAsync(vendor.Id, input.SupplierBillNumber, input.BillDate, ct);
            var ids = input.Lines.Select(l => l.ItemId).Distinct().ToList();
            var items = await db.InventoryItems.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
            var stocks = await db.ItemStocks.Include(x => x.Item).Where(x => x.BranchId == branchId && ids.Contains(x.ItemId)).ToDictionaryAsync(x => x.ItemId, ct);
            var bill = new PurchaseBill(await codes.NextAsync("PUR", cancellationToken: ct), branchId, vendor, input.Type, input.SupplierBillNumber, input.BillDate,
                input.Note, user.ToActor());
            bill.SetTotals(input.Totals(vatRate));
            db.PurchaseBills.Add(bill);
            foreach (var line in input.Lines)
            {
                if (!items.TryGetValue(line.ItemId, out var item)) throw new NotFoundException("Item");
                if (!stocks.TryGetValue(item.Id, out var stock)) db.ItemStocks.Add(stocks[item.Id] = stock = new ItemStock(item, branchId));
                stock.Receive(bill, line.Quantity, line.UnitPrice, await codes.NextAsync("LOT", cancellationToken: ct), line.ExpiryDate, input.IncludesVat && line.HasVat);
            }
            await db.SaveChangesAsync(ct);
            return bill.Code;
        }, ct);
    }

    /// <summary>Takes a wrongly entered bill out of stock and out of the totals. It stays visible with the reason.</summary>
    public async Task VoidAsync(Guid id, string reason, CancellationToken ct = default)
    {
        user.Demand(InventoryService.Denied, Permissions.InventoryManage);
        await db.RunExclusiveAsync(InventoryService.StockLock, async () =>
        {
            var bill = await db.PurchaseBills.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Bill");
            bill.Void(reason);
            foreach (var stock in await db.ItemStocks.Include(i => i.Item).Include(i => i.Transactions).Where(i => i.Transactions.Any(t => t.PurchaseBillId == id)).ToListAsync(ct))
                stock.ReverseBill(id);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    /// <summary>
    /// The same bill must not be entered twice, at whichever branch. Suppliers start their numbers again every fiscal year, so
    /// the same number from long before or after is a different bill.
    /// </summary>
    private async Task EnsureNotRecordedAsync(Guid vendorId, string? number, DateOnly date, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(number)) return;
        var n = number.Trim().ToLower();
        var (from, to) = (date.AddMonths(-6), date.AddMonths(6));
        var same = await db.PurchaseBills.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(b => b.VendorId == vendorId && b.Status != PurchaseBillStatus.Void
            && b.SupplierBillNumber != null && b.SupplierBillNumber.ToLower() == n && b.BillDate >= from && b.BillDate <= to, ct);
        if (same is not null) throw new DomainException($"Bill {same.SupplierBillNumber} from this vendor is already recorded as {same.Code}.");
    }
}
