using GodValley.Domain.Common;

namespace GodValley.Domain.Inventory;

public class UnitOfMeasure : AggregateRoot
{
    public string Title { get; private set; } = "";
    public string Symbol { get; private set; } = "";

    private UnitOfMeasure() { }
    public UnitOfMeasure(string title, string symbol) => Update(title, symbol);

    public void Update(string title, string symbol)
    {
        Title = Guard.NotEmpty(title, "Unit title", 50);
        Symbol = Guard.NotEmpty(symbol, "Symbol", 10);
    }
}

/// <summary>A supplier. It serves one branch, or all of them when no branch is set.</summary>
public class Vendor : AggregateRoot
{
    public Guid? BranchId { get; private set; }
    public string Name { get; private set; } = "";
    public string? ContactPerson { get; private set; }
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string? Address { get; private set; }
    public string? PanVatNumber { get; private set; }
    /// <summary>Decides which bills the vendor can give.</summary>
    public VendorRegistration Registration { get; private set; }
    public bool IsActive { get; private set; } = true;

    private Vendor() { }
    public Vendor(string name) => Update(name, null, null, null, null, null, VendorRegistration.NotSet, true);

    public void Update(string name, string? contactPerson, string? phone, string? email, string? address, string? panVat,
        VendorRegistration registration, bool isActive)
    {
        Name = Guard.NotEmpty(name, "Vendor name", 150);
        ContactPerson = Guard.Optional(contactPerson, "Contact person", 150);
        Phone = Guard.Optional(phone, "Phone", 30);
        Email = Guard.Optional(email, "Email", 200);
        Address = Guard.Optional(address, "Address", 300);
        PanVatNumber = Guard.Optional(panVat, "PAN/VAT", 30);
        if (PanVatNumber is null && registration is (VendorRegistration.Pan or VendorRegistration.Vat))
            throw new DomainException("Enter the PAN/VAT number of a registered vendor.");
        Registration = registration;
        IsActive = isActive;
    }

    public void SetBranch(Guid? branchId) => BranchId = branchId;

    /// <summary>
    /// Only a vendor registered for VAT can give a VAT bill, and only a registered one a PAN bill. Anyone can give an estimate.
    /// Nothing is ruled out while the registration isn't known.
    /// </summary>
    public bool CanIssue(PurchaseBillType type) => Registration == VendorRegistration.NotSet || type switch
    {
        PurchaseBillType.Vat => Registration == VendorRegistration.Vat,
        PurchaseBillType.Pan => Registration is VendorRegistration.Vat or VendorRegistration.Pan,
        _ => true,
    };

    /// <summary>The bill to expect from the vendor.</summary>
    public PurchaseBillType? UsualBill => Registration switch
    {
        VendorRegistration.Vat => PurchaseBillType.Vat,
        VendorRegistration.Pan => PurchaseBillType.Pan,
        VendorRegistration.None => PurchaseBillType.Estimate,
        _ => null,
    };
}

/// <summary>How a vendor is registered with the tax office. NotSet: added before this was asked.</summary>
public enum VendorRegistration { NotSet = 0, Vat = 1, Pan = 2, None = 3 }

/// <summary>Groups stock items, for example Vegetables, Linen or Cleaning. Shared by all branches.</summary>
public class ItemCategory : AggregateRoot
{
    public string Name { get; private set; } = "";

    private ItemCategory() { }
    public ItemCategory(string name) => Rename(name);

    public void Rename(string name) => Name = Guard.NotEmpty(name, "Category name", 100);
}

/// <summary>
/// The heading of something the resort buys and staff ask for (for example rice, towels or cleaning liquid). Shared by all
/// branches; what each of them has of it is its <see cref="ItemStock"/>.
/// </summary>
public class InventoryItem : AggregateRoot
{
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public Guid? CategoryId { get; private set; }
    public ItemCategory? Category { get; private set; }
    public Guid UnitId { get; private set; }
    public UnitOfMeasure? Unit { get; private set; }

    private InventoryItem() { }

    public InventoryItem(string code, string name, Guid unitId, Guid? categoryId)
    {
        Code = Guard.NotEmpty(code, "Code", 20).ToUpperInvariant();
        Update(name, unitId, categoryId);
    }

    public void Update(string name, Guid unitId, Guid? categoryId)
    {
        Name = Guard.NotEmpty(name, "Item name", 150);
        if (unitId == Guid.Empty) throw new DomainException("Unit of measure is required.");
        UnitId = unitId;
        CategoryId = categoryId;
    }
}

/// <summary>What one branch has of an item. It starts with the first purchase and changes only through purchase bills and handovers.</summary>
public class ItemStock : AggregateRoot, IBranchOwned
{
    private readonly List<StockTransaction> _transactions = [];

    public Guid ItemId { get; private set; }
    public InventoryItem? Item { get; private set; }
    /// <summary>Where the stock is kept.</summary>
    public Guid? BranchId { get; private set; }
    public decimal QuantityOnHand { get; private set; }
    public decimal LastUnitPrice { get; private set; }
    public IReadOnlyCollection<StockTransaction> Transactions => _transactions;

    private string Name => Item?.Name ?? "this item";

    private ItemStock() { }

    public ItemStock(InventoryItem item, Guid? branchId)
    {
        Item = item;
        ItemId = item.Id;
        BranchId = branchId;
    }

    /// <summary>Takes in one line of a supplier bill.</summary>
    public StockTransaction Receive(PurchaseBill bill, decimal quantity, decimal unitPrice, string lotNumber, DateOnly? expiryDate, bool hasVat = false)
    {
        CheckQuantity(quantity);
        Guard.NotNegative(unitPrice, "Unit price");
        if (bill.BranchId != BranchId) throw new DomainException($"{Name} belongs to another branch than the bill.");
        if (expiryDate < bill.BillDate) throw new DomainException($"{Name} expires before the bill date. Check the expiry date.");
        var tx = StockTransaction.Purchase(Id, bill, quantity, unitPrice, lotNumber, expiryDate, hasVat);
        _transactions.Add(tx);
        QuantityOnHand += quantity;
        LastUnitPrice = unitPrice;
        return tx;
    }

    /// <summary>Gives stock out to a department.</summary>
    public StockTransaction HandOver(StockHandover handover, decimal quantity, DateOnly date)
    {
        CheckQuantity(quantity);
        if (handover.BranchId != BranchId) throw new DomainException($"{Name} is kept at another branch.");
        if (quantity > QuantityOnHand) throw new DomainException($"Only {QuantityOnHand:0.###} {Name} in stock.");
        var tx = StockTransaction.Usage(Id, handover, quantity, LastUnitPrice, date);
        _transactions.Add(tx);
        QuantityOnHand -= quantity;
        return tx;
    }

    /// <summary>Takes a voided bill's quantities out again. Needs the item's transactions loaded.</summary>
    public void ReverseBill(Guid billId)
    {
        foreach (var tx in _transactions.Where(t => t.PurchaseBillId == billId && !t.IsVoided))
        {
            if (tx.Quantity > QuantityOnHand)
                throw new DomainException($"{Name} from this bill has already been handed over (only {QuantityOnHand:0.###} left), so the bill can't be voided.");
            tx.Void();
            QuantityOnHand -= tx.Quantity;
        }
        LastUnitPrice = _transactions.Where(t => t.Type == StockTransactionType.Purchase && !t.IsVoided)
            .OrderBy(t => t.Date).ThenBy(t => t.Id).LastOrDefault()?.UnitPrice ?? 0;
    }

    private void CheckQuantity(decimal quantity)
    {
        if (quantity <= 0) throw new DomainException($"Enter how much {Name}: the quantity must be greater than zero.");
        if (decimal.Round(quantity, 3) != quantity) throw new DomainException($"The quantity of {Name} can have at most 3 decimals.");
    }
}

/// <summary>Stock coming in (a line of a purchase bill) or going out (a line of a handover).</summary>
public class StockTransaction : Entity
{
    public Guid ItemStockId { get; private set; }
    public StockTransactionType Type { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public Guid? VendorId { get; private set; }
    public string? LotNumber { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    public DateOnly Date { get; private set; }
    public string? Note { get; private set; }
    public Guid? PurchaseBillId { get; private set; }
    /// <summary>On a bill with VAT: this line is taxed. Goods such as fresh vegetables are exempt.</summary>
    public bool HasVat { get; private set; }
    /// <summary>Empty for usage recorded before handovers were introduced.</summary>
    public Guid? HandoverId { get; private set; }
    /// <summary>Its bill was voided: kept for the record, but no longer counted.</summary>
    public bool IsVoided { get; private set; }
    public decimal Total => LineTotal(Quantity, UnitPrice);

    public static decimal LineTotal(decimal quantity, decimal unitPrice) => Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);

    private StockTransaction() { }

    internal static StockTransaction Purchase(Guid stockId, PurchaseBill bill, decimal quantity, decimal unitPrice, string lotNumber, DateOnly? expiryDate, bool hasVat) => new()
    {
        ItemStockId = stockId, Type = StockTransactionType.Purchase, Quantity = quantity, UnitPrice = unitPrice, VendorId = bill.VendorId,
        LotNumber = Guard.NotEmpty(lotNumber, "Lot number", 50), ExpiryDate = expiryDate, Date = bill.BillDate, PurchaseBillId = bill.Id, HasVat = hasVat,
    };

    internal static StockTransaction Usage(Guid stockId, StockHandover handover, decimal quantity, decimal unitPrice, DateOnly date) => new()
    {
        ItemStockId = stockId, Type = StockTransactionType.Usage, Quantity = quantity, UnitPrice = unitPrice, Date = date, HandoverId = handover.Id,
    };

    internal void Void() => IsVoided = true;
}

public enum StockTransactionType { Purchase = 0, Usage = 1 }
