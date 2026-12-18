namespace GodValley.Domain.Common;

/// <summary>
/// Service charge and VAT rules. Service charge is applied to the amount after discount and VAT is applied
/// to the amount after discount plus service charge (standard practice for Nepali hotels and restaurants).
/// </summary>
public sealed record TaxPolicy(decimal ServiceChargeRate, decimal VatRate)
{
    public static TaxPolicy NepalDefault => new(0.10m, 0.13m);

    public PriceBreakdown Calculate(decimal subtotal, decimal discountPercent = 0, decimal additionalCharges = 0)
    {
        if (discountPercent is < 0 or > 100) throw new DomainException("Discount must be between 0 and 100 percent.");
        var gross = subtotal + additionalCharges;
        var discount = Math.Round(gross * discountPercent / 100m, 2);
        var taxable = gross - discount;
        var serviceCharge = Math.Round(taxable * ServiceChargeRate, 2);
        var vat = Math.Round((taxable + serviceCharge) * VatRate, 2);
        return new PriceBreakdown(subtotal, additionalCharges, discount, serviceCharge, vat, taxable + serviceCharge + vat);
    }
}

public sealed record PriceBreakdown(
    decimal Subtotal, decimal AdditionalCharges, decimal Discount, decimal ServiceCharge, decimal Vat, decimal GrandTotal);
