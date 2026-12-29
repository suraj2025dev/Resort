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
    public PurchaseBillType Type { get; private set; }
    public decimal SubTotal { get; private set; }
    /// <summary>Set when the discount was given as a percentage; <see cref="Discount"/> is always the amount.</summary>
    public decimal? DiscountPercent { get; private set; }
    public decimal Discount { get; private set; }
    /// <summary>What the VAT is charged on, after discount.</summary>
    public decimal TaxableAmount { get; private set; }
    /// <summary>The rate on the day it was recorded, for example 0.13. Empty without VAT, and on bills whose VAT was typed in.</summary>
    public decimal? VatRate { get; private set; }
    public decimal Vat { get; private set; }
    public decimal GrandTotal { get; private set; }
    public string? Note { get; private set; }
    public string? RecordedByUserId { get; private set; }
    public string? RecordedByName { get; private set; }
    public PurchaseBillStatus Status { get; private set; }
    public string? VoidReason { get; private set; }

    private PurchaseBill() { }

    public PurchaseBill(string code, Guid? branchId, Vendor vendor, PurchaseBillType type, string? supplierBillNumber, DateOnly billDate, string? note, Actor recordedBy)
    {
        if (type is not (PurchaseBillType.Vat or PurchaseBillType.Pan or PurchaseBillType.Estimate)) throw new DomainException("Choose if it is a VAT, PAN or estimated bill.");
        if (vendor.BranchId is not null && vendor.BranchId != branchId) throw new DomainException($"{vendor.Name} is a vendor of another branch.");
        if (!vendor.CanIssue(type))
            throw new DomainException($"{vendor.Name} is {(vendor.Registration == VendorRegistration.Pan ? "registered for PAN only" : "not registered for PAN or VAT")}, so this can't be a {(type == PurchaseBillType.Vat ? "VAT" : "PAN")} bill. Change the bill type, or the vendor's registration under Vendors.");
        Code = Guard.NotEmpty(code, "Code", 20);
        BranchId = branchId;
        VendorId = vendor.Id;
        Type = type;
        SupplierBillNumber = Guard.Optional(supplierBillNumber, "Bill number", 50);
        if (SupplierBillNumber is null && type != PurchaseBillType.Estimate) throw new DomainException("Enter the number printed on the bill. Only an estimated bill can be without one.");
        BillDate = billDate;
        Note = Guard.Optional(note, "Note", 500);
        RecordedByUserId = recordedBy.UserId;
        RecordedByName = recordedBy.Name;
    }

    public void SetTotals(PurchaseTotals totals)
    {
        if (totals.VatRate is not null && Type != PurchaseBillType.Vat) throw new DomainException("Only a VAT bill can include VAT.");
        SubTotal = totals.SubTotal;
        DiscountPercent = totals.DiscountPercent;
        Discount = totals.Discount;
        TaxableAmount = totals.TaxableAmount;
        VatRate = totals.VatRate;
        Vat = totals.Vat;
        GrandTotal = totals.GrandTotal;
    }

    public void Void(string reason)
    {
        if (Status == PurchaseBillStatus.Void) throw new DomainException("This bill is already voided.");
        VoidReason = Guard.NotEmpty(reason, "Reason", 300);
        Status = PurchaseBillStatus.Void;
    }
}

public enum PurchaseBillStatus { Recorded = 0, Void = 1 }

/// <summary>
/// What the supplier gave. An estimated bill is not a legal tax document and is kept for the record only.
/// Unspecified: recorded before the type was asked.
/// </summary>
public enum PurchaseBillType { Unspecified = 0, Vat = 1, Pan = 2, Estimate = 3 }

/// <summary>The sums at the foot of a bill.</summary>
public sealed record PurchaseTotals(decimal SubTotal, decimal? DiscountPercent, decimal Discount, decimal TaxableAmount, decimal? VatRate, decimal Vat)
{
    public decimal GrandTotal => SubTotal - Discount + Vat;

    /// <param name="taxed">The part of <paramref name="subTotal"/> that VAT is charged on. The discount is spread evenly over all lines.</param>
    /// <param name="discount">A percentage or an amount, see <paramref name="inPercent"/>.</param>
    /// <param name="vatRate">Null when the bill has no VAT.</param>
    public static PurchaseTotals Calculate(decimal subTotal, decimal taxed, decimal discount, bool inPercent, decimal? vatRate)
    {
        Guard.NotNegative(discount, "Discount");
        if (inPercent && discount > 100) throw new DomainException("The discount can't be more than 100%.");
        var amount = Round(inPercent ? subTotal * discount / 100 : discount);
        if (amount > subTotal) throw new DomainException("The discount can't be more than the items cost.");
        if (vatRate is null || taxed == 0) return new PurchaseTotals(subTotal, inPercent && discount > 0 ? discount : null, amount, 0, null, 0);
        var taxable = Round(taxed - amount * taxed / subTotal);
        return new PurchaseTotals(subTotal, inPercent && discount > 0 ? discount : null, amount, taxable, vatRate, Round(taxable * vatRate.Value));
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
