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

public class Vendor : AggregateRoot
{
    public string Name { get; private set; } = "";
    public string? ContactPerson { get; private set; }
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string? Address { get; private set; }
    public string? PanVatNumber { get; private set; }
    public bool IsActive { get; private set; } = true;

    private Vendor() { }
    public Vendor(string name) => Update(name, null, null, null, null, null, true);

    public void Update(string name, string? contactPerson, string? phone, string? email, string? address, string? panVat, bool isActive)
    {
        Name = Guard.NotEmpty(name, "Vendor name", 150);
        ContactPerson = Guard.Optional(contactPerson, "Contact person", 150);
        Phone = Guard.Optional(phone, "Phone", 30);
        Email = Guard.Optional(email, "Email", 200);
        Address = Guard.Optional(address, "Address", 300);
        PanVatNumber = Guard.Optional(panVat, "PAN/VAT", 30);
        IsActive = isActive;
    }
}

/// <summary>A stock item (for example rice, towels or cleaning liquid). Quantity changes only through transactions.</summary>
public class InventoryItem : AggregateRoot, IBranchOwned
{
    private readonly List<StockTransaction> _transactions = [];

    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string? Category { get; private set; }
    public Guid UnitId { get; private set; }
    public UnitOfMeasure? Unit { get; private set; }
    /// <summary>Where the stock is kept.</summary>
    public Guid? BranchId { get; private set; }
    public decimal QuantityOnHand { get; private set; }
    public decimal ReorderLevel { get; private set; }
    public decimal LastUnitPrice { get; private set; }
    public IReadOnlyCollection<StockTransaction> Transactions => _transactions;

    public bool IsLowStock => QuantityOnHand <= ReorderLevel;

    private InventoryItem() { }

    public InventoryItem(string code, string name, Guid unitId, decimal reorderLevel, string? category)
    {
        Code = Guard.NotEmpty(code, "Code", 20).ToUpperInvariant();
        Update(name, unitId, reorderLevel, category);
    }

    public void Update(string name, Guid unitId, decimal reorderLevel, string? category)
    {
        Name = Guard.NotEmpty(name, "Item name", 150);
        if (unitId == Guid.Empty) throw new DomainException("Unit of measure is required.");
        UnitId = unitId;
        ReorderLevel = Guard.NotNegative(reorderLevel, "Reorder level");
        Category = Guard.Optional(category, "Category", 100);
    }

    public void SetBranch(Guid? branchId) => BranchId = branchId;

    public StockTransaction Purchase(decimal quantity, decimal unitPrice, Guid? vendorId, string? lotNumber, DateOnly? expiryDate,
        DateOnly date, string? note)
    {
        if (quantity <= 0) throw new DomainException("Quantity must be greater than zero.");
        Guard.NotNegative(unitPrice, "Unit price");
        var tx = new StockTransaction(Id, StockTransactionType.Purchase, quantity, unitPrice, vendorId, lotNumber, expiryDate, date, note);
        _transactions.Add(tx);
        QuantityOnHand += quantity;
        LastUnitPrice = unitPrice;
        return tx;
    }

    public StockTransaction Use(decimal quantity, DateOnly date, string? note)
    {
        if (quantity <= 0) throw new DomainException("Quantity must be greater than zero.");
        if (quantity > QuantityOnHand) throw new DomainException($"Only {QuantityOnHand:0.##} {Name} in stock.");
        var tx = new StockTransaction(Id, StockTransactionType.Usage, quantity, LastUnitPrice, null, null, null, date, note);
        _transactions.Add(tx);
        QuantityOnHand -= quantity;
        return tx;
    }
}

public class StockTransaction : Entity
{
    public Guid InventoryItemId { get; private set; }
    public StockTransactionType Type { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public Guid? VendorId { get; private set; }
    public string? LotNumber { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    public DateOnly Date { get; private set; }
    public string? Note { get; private set; }
    public decimal Total => Quantity * UnitPrice;

    private StockTransaction() { }

    internal StockTransaction(Guid itemId, StockTransactionType type, decimal quantity, decimal unitPrice, Guid? vendorId,
        string? lotNumber, DateOnly? expiryDate, DateOnly date, string? note)
    {
        InventoryItemId = itemId;
        Type = type;
        Quantity = quantity;
        UnitPrice = unitPrice;
        VendorId = vendorId;
        LotNumber = Guard.Optional(lotNumber, "Lot number", 50);
        ExpiryDate = expiryDate;
        Date = date;
        Note = Guard.Optional(note, "Note", 500);
    }
}

public enum StockTransactionType { Purchase = 0, Usage = 1 }
