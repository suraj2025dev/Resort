using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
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
    public decimal Discount { get; set; }
    public decimal Vat { get; set; }
    public string? Note { get; set; }
    public List<PurchaseLineInput> Lines { get; set; } = [];

    public decimal SubTotal => Lines.Sum(l => l.Total);
    public decimal GrandTotal => SubTotal - Discount + Vat;
}

public class PurchaseLineInput
{
    public Guid ItemId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public decimal Total => StockTransaction.LineTotal(Quantity, UnitPrice);
}

public sealed record PurchaseBillFilter(string? Search = null, Guid? VendorId = null, DateOnly? From = null, DateOnly? To = null, Guid? BranchId = null);

public sealed record PurchaseBillRowDto(Guid Id, string Code, DateOnly BillDate, string? Vendor, string? SupplierBillNumber, int Items,
    decimal GrandTotal, PurchaseBillStatus Status, string? RecordedBy, string? BranchName);

/// <param name="Total">Sum of all bills that match, not only this page. Voided bills don't count.</param>
public sealed record PurchaseBillListDto(PagedResult<PurchaseBillRowDto> Bills, decimal Total);

public sealed record PurchaseBillLineDto(string ItemCode, string ItemName, string Unit, decimal Quantity, decimal UnitPrice, decimal Total,
    string? LotNumber, DateOnly? ExpiryDate);

public sealed record PurchaseBillDto(PurchaseBill Bill, Vendor? Vendor, string? BranchName, IReadOnlyList<PurchaseBillLineDto> Lines);

/// <summary>Records supplier bills. Each bill brings all its items into stock at once, with a lot number per line.</summary>
public class PurchaseService(IAppDbContext db, ICodeGenerator codes, BranchService branches, ICurrentUser user, IClock clock)
{
    public async Task<PurchaseBillListDto> ListAsync(PurchaseBillFilter filter, int page, int pageSize, CancellationToken ct = default)
    {
        var q = db.PurchaseBills.AsNoTracking();
        if (filter.BranchId is not null) q = q.Where(b => b.BranchId == filter.BranchId);
        if (filter.VendorId is not null) q = q.Where(b => b.VendorId == filter.VendorId);
        if (filter.From is not null) q = q.Where(b => b.BillDate >= filter.From);
        if (filter.To is not null) q = q.Where(b => b.BillDate <= filter.To);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim().ToLower();
            q = q.Where(b => b.Code.ToLower().Contains(s) || (b.SupplierBillNumber != null && b.SupplierBillNumber.ToLower().Contains(s))
                || db.Vendors.Any(v => v.Id == b.VendorId && v.Name.ToLower().Contains(s))
                || db.InventoryItems.Any(i => i.Transactions.Any(t => t.PurchaseBillId == b.Id
                    && (i.Name.ToLower().Contains(s) || i.Code.ToLower().Contains(s) || (t.LotNumber != null && t.LotNumber.ToLower().Contains(s))))));
        }
        var count = await q.CountAsync(ct);
        var total = await q.Where(b => b.Status != PurchaseBillStatus.Void).SumAsync(b => b.GrandTotal, ct);
        var names = await branches.NamesAsync(ct);
        var rows = await q.OrderByDescending(b => b.BillDate).ThenByDescending(b => b.Code).Page(page, pageSize).Select(b => new
        {
            Bill = b, Vendor = db.Vendors.Where(v => v.Id == b.VendorId).Select(v => v.Name).FirstOrDefault(),
            Items = db.InventoryItems.SelectMany(i => i.Transactions).Count(t => t.PurchaseBillId == b.Id),
        }).ToListAsync(ct);
        return new PurchaseBillListDto(new PagedResult<PurchaseBillRowDto>(rows.Select(x => new PurchaseBillRowDto(x.Bill.Id, x.Bill.Code, x.Bill.BillDate,
            x.Vendor, x.Bill.SupplierBillNumber, x.Items, x.Bill.GrandTotal, x.Bill.Status, x.Bill.RecordedByName,
            x.Bill.BranchId is { } b ? names.GetValueOrDefault(b) : null)).ToList(), count, page, pageSize), total);
    }

    public async Task<PurchaseBillDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var bill = await db.PurchaseBills.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct);
        if (bill is null) return null;
        var vendor = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(v => v.Id == bill.VendorId, ct);
        var lines = await db.InventoryItems.AsNoTracking()
            .SelectMany(i => i.Transactions.Where(t => t.PurchaseBillId == id).Select(t => new { t, i.Code, i.Name, Unit = i.Unit!.Symbol }))
            .OrderBy(x => x.t.LotNumber).ThenBy(x => x.t.Id).ToListAsync(ct);
        return new PurchaseBillDto(bill, vendor, bill.BranchId is { } b ? (await branches.NamesAsync(ct)).GetValueOrDefault(b) : null,
            lines.Select(x => new PurchaseBillLineDto(x.Code, x.Name, x.Unit, x.t.Quantity, x.t.UnitPrice, x.t.Total, x.t.LotNumber, x.t.ExpiryDate)).ToList());
    }

    public async Task<Guid> RecordAsync(PurchaseBillInput input, CancellationToken ct = default)
    {
        user.Demand(InventoryService.Denied, Permissions.InventoryManage);
        if (input.Lines.Count == 0) throw new DomainException("Add at least one item from the bill.");
        if (input.Lines.FindIndex(l => l.ItemId == Guid.Empty) is >= 0 and var empty) throw new DomainException($"Choose the item on line {empty + 1}, or remove the line.");
        if (input.BillDate == default) throw new DomainException("Enter the bill date.");
        if (input.BillDate > clock.Today) throw new DomainException("The bill date can't be in the future.");
        if (input.VendorId is not { } vendorId || !await db.Vendors.AnyAsync(v => v.Id == vendorId, ct)) throw new DomainException("Choose the vendor.");
        var branchId = await branches.RequireAsync(input.BranchId, "the bill", ct);

        return await db.RunExclusiveAsync(InventoryService.StockLock, async () =>
        {
            await EnsureNotRecordedAsync(vendorId, input.SupplierBillNumber, input.BillDate, ct);
            var ids = input.Lines.Select(l => l.ItemId).Distinct().ToList();
            var items = await db.InventoryItems.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
            var bill = new PurchaseBill(await codes.NextAsync("PUR", cancellationToken: ct), branchId, vendorId, input.SupplierBillNumber, input.BillDate,
                input.Note, user.ToActor());
            bill.SetTotals(input.SubTotal, input.Discount, input.Vat);
            db.PurchaseBills.Add(bill);
            foreach (var line in input.Lines)
            {
                if (!items.TryGetValue(line.ItemId, out var item)) throw new NotFoundException("Item");
                item.Receive(bill, line.Quantity, line.UnitPrice, await codes.NextAsync("LOT", cancellationToken: ct), line.ExpiryDate);
            }
            await db.SaveChangesAsync(ct);
            return bill.Id;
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
            foreach (var item in await db.InventoryItems.Include(i => i.Transactions).Where(i => i.Transactions.Any(t => t.PurchaseBillId == id)).ToListAsync(ct))
                item.ReverseBill(id);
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
