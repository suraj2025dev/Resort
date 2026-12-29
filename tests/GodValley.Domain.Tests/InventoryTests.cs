using GodValley.Domain.Common;
using GodValley.Domain.Inventory;

namespace GodValley.Domain.Tests;

public class InventoryTests
{
    private static readonly Actor Manager = new("u1", "Maya");
    private static readonly DateOnly Day = new(2026, 12, 28);

    private static InventoryItem Item(string name = "Potato") => new(name[..3], name, Guid.NewGuid(), null);
    private static ItemStock Stock(Guid? branch = null) => new(Item(), branch);

    private static Vendor Vendor(VendorRegistration registration = VendorRegistration.NotSet, Guid? branch = null)
    {
        var vendor = new Vendor("Dharan Traders");
        vendor.Update("Dharan Traders", null, null, null, null, "601234567", registration, true);
        vendor.SetBranch(branch);
        return vendor;
    }

    private static PurchaseBill Bill(Guid? branch = null, Vendor? vendor = null, PurchaseBillType type = PurchaseBillType.Vat, string? number = "45") =>
        new("PUR000001", branch, vendor ?? Vendor(), type, number, Day, null, Manager);

    private static StockHandover Handover(Guid? branch = null) =>
        new("HND000001", branch, null, Guid.NewGuid(), "Kitchen", Guid.NewGuid(), "Hari", Manager, DateTime.UtcNow, null);

    private static StockRequest Request(params (InventoryItem Item, decimal Quantity)[] lines)
    {
        var request = new StockRequest("REQ000001", null, Guid.NewGuid(), "Kitchen", new Actor("u2", "Hari"), null, null);
        foreach (var (item, quantity) in lines) request.AddLine(item, quantity);
        return request;
    }

    [Fact]
    public void A_bill_brings_items_in_and_a_handover_takes_them_out()
    {
        var item = Stock();
        item.Receive(Bill(), 10, 60, "LOT000001", null);
        var usage = item.HandOver(Handover(), 1.5m, Day);
        Assert.Equal(8.5m, item.QuantityOnHand);
        Assert.Equal(60, item.LastUnitPrice);
        Assert.Equal(90, usage.Total);
    }

    [Fact]
    public void More_than_the_stock_cannot_be_handed_over()
    {
        var item = Stock();
        item.Receive(Bill(), 1, 60, "LOT000001", null);
        Assert.Throws<DomainException>(() => item.HandOver(Handover(), 1.001m, Day));
        Assert.Equal(1, item.QuantityOnHand);
    }

    [Fact]
    public void Stock_of_another_branch_cannot_be_used()
    {
        var item = Stock(Guid.NewGuid());
        Assert.Throws<DomainException>(() => item.Receive(Bill(Guid.NewGuid()), 1, 1, "LOT000001", null));
        Assert.Throws<DomainException>(() => item.HandOver(Handover(Guid.NewGuid()), 1, Day));
    }

    [Fact]
    public void Voiding_a_bill_takes_its_items_out_again_and_restores_the_last_price()
    {
        var item = Stock();
        var (first, wrong) = (Bill(), Bill());
        item.Receive(first, 5, 50, "LOT000001", null);
        item.Receive(wrong, 100, 500, "LOT000002", null);
        item.ReverseBill(wrong.Id);
        Assert.Equal(5, item.QuantityOnHand);
        Assert.Equal(50, item.LastUnitPrice);
        Assert.Equal(2, item.Transactions.Count); // the voided line is kept
    }

    [Fact]
    public void A_bill_whose_items_were_given_out_cannot_be_voided()
    {
        var item = Stock();
        var bill = Bill();
        item.Receive(bill, 5, 50, "LOT000001", null);
        item.HandOver(Handover(), 1, Day);
        Assert.Throws<DomainException>(() => item.ReverseBill(bill.Id));
    }

    [Theory]
    [InlineData(10, true, 1000, 100, 900, 117, 1017)] // 10% off everything, all taxed
    [InlineData(100, false, 1000, 100, 900, 117, 1017)] // the same as an amount
    [InlineData(10, true, 400, 100, 360, 46.8, 946.8)] // only 400 of the 1000 is taxed
    [InlineData(0, true, 1000, 0, 1000, 130, 1130)]
    public void Vat_is_charged_on_the_taxed_items_after_discount(decimal discount, bool percent, decimal taxed, decimal amount, decimal taxable, decimal vat, decimal total)
    {
        var t = PurchaseTotals.Calculate(1000, taxed, discount, percent, 0.13m);
        Assert.Equal((amount, taxable, vat, total), (t.Discount, t.TaxableAmount, t.Vat, t.GrandTotal));
    }

    [Fact]
    public void Without_vat_only_the_discount_counts()
    {
        var t = PurchaseTotals.Calculate(1000, 1000, 5, true, null);
        Assert.Equal((950m, 0m, null), (t.GrandTotal, t.Vat, t.VatRate));
        Assert.Throws<DomainException>(() => PurchaseTotals.Calculate(1000, 0, 101, true, null));
        Assert.Throws<DomainException>(() => PurchaseTotals.Calculate(1000, 0, 1001, false, null));
        Assert.Throws<DomainException>(() => Bill(type: PurchaseBillType.Pan).SetTotals(PurchaseTotals.Calculate(1000, 1000, 0, true, 0.13m)));
    }

    [Theory]
    [InlineData(VendorRegistration.Vat, true, true)]
    [InlineData(VendorRegistration.Pan, false, true)]
    [InlineData(VendorRegistration.None, false, false)]
    [InlineData(VendorRegistration.NotSet, true, true)]
    public void The_vendors_registration_decides_which_bills_are_possible(VendorRegistration registration, bool vat, bool pan)
    {
        var vendor = Vendor(registration);
        Assert.Equal(vat, Record.Exception(() => Bill(vendor: vendor, type: PurchaseBillType.Vat)) is null);
        Assert.Equal(pan, Record.Exception(() => Bill(vendor: vendor, type: PurchaseBillType.Pan)) is null);
        Bill(vendor: vendor, type: PurchaseBillType.Estimate, number: null);
    }

    [Fact]
    public void A_tax_bill_needs_its_number_and_a_vendor_of_the_branch()
    {
        Assert.Throws<DomainException>(() => Bill(number: " "));
        Assert.Throws<DomainException>(() => Bill(Guid.NewGuid(), Vendor(branch: Guid.NewGuid())));
        Assert.Throws<DomainException>(() => Bill(type: PurchaseBillType.Unspecified));
    }

    [Fact]
    public void A_request_stays_open_until_everything_is_handed_over()
    {
        var (potato, onion) = (Item(), Item("Onion"));
        var request = Request((potato, 2), (onion, 1));
        request.RecordHandover(potato.Id, 2);
        Assert.Equal(StockRequestStatus.PartlyHandedOver, request.Status);
        request.RecordHandover(onion.Id, 1);
        Assert.Equal(StockRequestStatus.HandedOver, request.Status);
        Assert.Throws<DomainException>(() => request.RecordHandover(onion.Id, 1));
    }

    [Fact]
    public void Only_requested_items_can_be_handed_over_with_a_request()
    {
        var request = Request((Item(), 2));
        Assert.Throws<DomainException>(() => request.RecordHandover(Guid.NewGuid(), 1));
    }

    [Fact]
    public void A_request_cannot_list_an_item_twice()
    {
        var item = Item();
        Assert.Throws<DomainException>(() => Request((item, 1), (item, 2)));
    }

    [Fact]
    public void Closing_a_partly_given_request_keeps_it_as_handed_over()
    {
        var item = Item();
        var (untouched, partly) = (Request((item, 2)), Request((item, 2)));
        partly.RecordHandover(item.Id, 1);
        Assert.Throws<DomainException>(() => partly.Cancel("Hari"));
        untouched.Decline("No budget", "Maya");
        partly.Decline("No more in stock", "Maya");
        Assert.Equal(StockRequestStatus.Declined, untouched.Status);
        Assert.Equal(StockRequestStatus.HandedOver, partly.Status);
    }
}
