using GodValley.Domain.Common;

namespace GodValley.Domain.Inventory;

/// <summary>
/// One supplier bill, entered as it is printed. Its lines are the <see cref="StockTransaction"/>s that brought the items into
/// stock. A bill is never edited: a wrong one is voided with a reason and entered again, so the accounts can be audited.
/// </summary>
public class PurchaseBill : AggregateRoot, IBranchOwned
{
    public string Code { get; private set; } = "";
    public Guid? BranchId { get; private set; }
    /// <summary>Always set for new bills; purchases from before bills were introduced may have none.</summary>
    public Guid? VendorId { get; private set; }
    /// <summary>The number printed on the supplier's bill.</summary>
    public string? SupplierBillNumber { get; private set; }
    public DateOnly BillDate { get; private set; }
    public decimal SubTotal { get; private set; }
    public decimal Discount { get; private set; }
    public decimal Vat { get; private set; }
    public decimal GrandTotal { get; private set; }
    public string? Note { get; private set; }
    public string? RecordedByUserId { get; private set; }
    public string? RecordedByName { get; private set; }
    public PurchaseBillStatus Status { get; private set; }
    public string? VoidReason { get; private set; }

    private PurchaseBill() { }

    public PurchaseBill(string code, Guid? branchId, Guid vendorId, string? supplierBillNumber, DateOnly billDate, string? note, Actor recordedBy)
    {
        if (vendorId == Guid.Empty) throw new DomainException("Choose the vendor.");
        Code = Guard.NotEmpty(code, "Code", 20);
        BranchId = branchId;
        VendorId = vendorId;
        SupplierBillNumber = Guard.Optional(supplierBillNumber, "Bill number", 50);
        BillDate = billDate;
        Note = Guard.Optional(note, "Note", 500);
        RecordedByUserId = recordedBy.UserId;
        RecordedByName = recordedBy.Name;
    }

    public void SetTotals(decimal subTotal, decimal discount, decimal vat)
    {
        SubTotal = Guard.NotNegative(subTotal, "Subtotal");
        Discount = Guard.NotNegative(discount, "Discount");
        Vat = Guard.NotNegative(vat, "VAT");
        if (discount > subTotal) throw new DomainException("The discount can't be more than the items cost.");
        GrandTotal = subTotal - discount + vat;
    }

    public void Void(string reason)
    {
        if (Status == PurchaseBillStatus.Void) throw new DomainException("This bill is already voided.");
        VoidReason = Guard.NotEmpty(reason, "Reason", 300);
        Status = PurchaseBillStatus.Void;
    }
}

public enum PurchaseBillStatus { Recorded = 0, Void = 1 }
