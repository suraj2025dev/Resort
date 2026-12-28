using GodValley.Domain.Common;
using GodValley.Domain.Inventory;

namespace GodValley.Domain.Tests;

public class InventoryTests
{
    private static readonly Actor Manager = new("u1", "Maya");
    private static readonly DateOnly Day = new(2026, 12, 28);

    private static InventoryItem Item(string name = "Potato", Guid? branch = null)
    {
        var item = new InventoryItem(name[..3], name, Guid.NewGuid(), null);
        item.SetBranch(branch);
        return item;
    }

    private static PurchaseBill Bill(Guid? branch = null) => new("PUR000001", branch, Guid.NewGuid(), "45", Day, null, Manager);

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
        var item = Item();
        item.Receive(Bill(), 10, 60, "LOT000001", null);
        var usage = item.HandOver(Handover(), 1.5m, Day);
        Assert.Equal(8.5m, item.QuantityOnHand);
        Assert.Equal(60, item.LastUnitPrice);
        Assert.Equal(90, usage.Total);
    }

    [Fact]
    public void More_than_the_stock_cannot_be_handed_over()
    {
        var item = Item();
        item.Receive(Bill(), 1, 60, "LOT000001", null);
        Assert.Throws<DomainException>(() => item.HandOver(Handover(), 1.001m, Day));
        Assert.Equal(1, item.QuantityOnHand);
    }

    [Fact]
    public void Stock_of_another_branch_cannot_be_used()
    {
        var item = Item(branch: Guid.NewGuid());
        Assert.Throws<DomainException>(() => item.Receive(Bill(Guid.NewGuid()), 1, 1, "LOT000001", null));
        Assert.Throws<DomainException>(() => item.HandOver(Handover(Guid.NewGuid()), 1, Day));
    }

    [Fact]
    public void Voiding_a_bill_takes_its_items_out_again_and_restores_the_last_price()
    {
        var item = Item();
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
        var item = Item();
        var bill = Bill();
        item.Receive(bill, 5, 50, "LOT000001", null);
        item.HandOver(Handover(), 1, Day);
        Assert.Throws<DomainException>(() => item.ReverseBill(bill.Id));
    }

    [Fact]
    public void Bill_total_is_subtotal_less_discount_plus_vat()
    {
        var bill = Bill();
        bill.SetTotals(1000, 100, 117);
        Assert.Equal(1017, bill.GrandTotal);
        Assert.Throws<DomainException>(() => bill.SetTotals(100, 101, 0));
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
