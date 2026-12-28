using GodValley.Domain.Common;

namespace GodValley.Domain.Inventory;

/// <summary>A department asking the inventory manager for items. It can be handed over in several parts.</summary>
public class StockRequest : AggregateRoot, IBranchOwned
{
    private readonly List<StockRequestLine> _lines = [];

    public string Code { get; private set; } = "";
    public Guid? BranchId { get; private set; }
    public Guid? DepartmentId { get; private set; }
    public string DepartmentName { get; private set; } = "";
    public string? RequestedByUserId { get; private set; }
    public string RequestedByName { get; private set; } = "";
    /// <summary>The requester's staff record, if they have one: the likely person to receive the items.</summary>
    public Guid? RequestedByStaffId { get; private set; }
    public string? Note { get; private set; }
    public StockRequestStatus Status { get; private set; }
    /// <summary>Who declined, closed or cancelled it, and why.</summary>
    public string? ClosedByName { get; private set; }
    public string? ClosedReason { get; private set; }
    public IReadOnlyCollection<StockRequestLine> Lines => _lines;

    public bool IsOpen => Status is StockRequestStatus.Pending or StockRequestStatus.PartlyHandedOver;

    private StockRequest() { }

    public StockRequest(string code, Guid? branchId, Guid departmentId, string departmentName, Actor requestedBy, Guid? requestedByStaffId, string? note)
    {
        Code = Guard.NotEmpty(code, "Code", 20);
        BranchId = branchId;
        DepartmentId = departmentId;
        DepartmentName = Guard.NotEmpty(departmentName, "Department", 100);
        RequestedByUserId = requestedBy.UserId;
        RequestedByName = requestedBy.Name;
        RequestedByStaffId = requestedByStaffId;
        Note = Guard.Optional(note, "Note", 500);
    }

    public void AddLine(InventoryItem item, decimal quantity)
    {
        if (item.BranchId != BranchId) throw new DomainException($"{item.Name} is kept at another branch.");
        if (quantity <= 0) throw new DomainException($"Enter how much {item.Name} is needed.");
        if (decimal.Round(quantity, 3) != quantity) throw new DomainException($"The quantity of {item.Name} can have at most 3 decimals.");
        if (_lines.Any(l => l.InventoryItemId == item.Id)) throw new DomainException($"{item.Name} is on the request twice. Put the whole quantity on one line.");
        _lines.Add(new StockRequestLine(Id, item.Id, quantity));
    }

    /// <summary>Notes that some of an item was handed over. The manager may give more than asked for, but only items on the request.</summary>
    public void RecordHandover(Guid itemId, decimal quantity)
    {
        EnsureOpen();
        var line = _lines.FirstOrDefault(l => l.InventoryItemId == itemId)
            ?? throw new DomainException("Only items on the request can be handed over with it. Use a separate handover for anything else.");
        line.Give(quantity);
        Status = _lines.All(l => l.Remaining == 0) ? StockRequestStatus.HandedOver : StockRequestStatus.PartlyHandedOver;
    }

    /// <summary>The manager won't hand over (the rest of) it. A request that was partly given counts as handed over.</summary>
    public void Decline(string reason, string by)
    {
        EnsureOpen();
        ClosedReason = Guard.NotEmpty(reason, "Reason", 300);
        ClosedByName = by;
        Status = Status == StockRequestStatus.PartlyHandedOver ? StockRequestStatus.HandedOver : StockRequestStatus.Declined;
    }

    /// <summary>The requester no longer needs it.</summary>
    public void Cancel(string by)
    {
        if (Status != StockRequestStatus.Pending) throw new DomainException("Only a request that nothing was handed over for can be cancelled.");
        ClosedByName = by;
        Status = StockRequestStatus.Cancelled;
    }

    private void EnsureOpen()
    {
        if (!IsOpen) throw new DomainException($"Request {Code} is already closed.");
    }
}

public class StockRequestLine : Entity
{
    public Guid StockRequestId { get; private set; }
    public Guid InventoryItemId { get; private set; }
    public InventoryItem? Item { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal QuantityGiven { get; private set; }
    public decimal Remaining => Math.Max(0, Quantity - QuantityGiven);

    private StockRequestLine() { }

    internal StockRequestLine(Guid requestId, Guid itemId, decimal quantity)
    {
        StockRequestId = requestId;
        InventoryItemId = itemId;
        Quantity = quantity;
    }

    internal void Give(decimal quantity) => QuantityGiven += quantity;
}

public enum StockRequestStatus { Pending = 0, PartlyHandedOver = 1, HandedOver = 2, Declined = 3, Cancelled = 4 }
