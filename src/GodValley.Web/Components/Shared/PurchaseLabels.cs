using GodValley.Domain.Inventory;

namespace GodValley.Web.Components.Shared;

/// <summary>What bill types and vendor registrations are called on screen, and the ones to choose from.</summary>
public static class PurchaseLabels
{
    public static readonly PurchaseBillType[] BillTypes = [PurchaseBillType.Vat, PurchaseBillType.Pan, PurchaseBillType.Estimate];
    public static readonly VendorRegistration[] Registrations =
        [VendorRegistration.NotSet, VendorRegistration.Vat, VendorRegistration.Pan, VendorRegistration.None];

    public static string Of(PurchaseBillType type) => type switch
    {
        PurchaseBillType.Vat => "VAT bill",
        PurchaseBillType.Pan => "PAN bill",
        PurchaseBillType.Estimate => "Estimated bill",
        _ => "-",
    };

    public static string Of(VendorRegistration registration) => registration switch
    {
        VendorRegistration.Vat => "Registered for VAT",
        VendorRegistration.Pan => "Registered for PAN",
        VendorRegistration.None => "Not registered",
        _ => "Not recorded",
    };
}
