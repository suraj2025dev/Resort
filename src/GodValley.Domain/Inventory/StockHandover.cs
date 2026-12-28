using GodValley.Domain.Common;

namespace GodValley.Domain.Inventory;

/// <summary>
/// Items given to a department: who handed them over, who received them and when. The items are the
/// <see cref="StockTransaction"/>s that took them out of stock. Names are kept as they were at the time.
/// </summary>
public class StockHandover : AggregateRoot, IBranchOwned
{
    public string Code { get; private set; } = "";
    public Guid? BranchId { get; private set; }
    /// <summary>The request it fulfils; empty when the manager handed the items over directly.</summary>
    public Guid? StockRequestId { get; private set; }
    public Guid? DepartmentId { get; private set; }
    public string DepartmentName { get; private set; } = "";
    public Guid? ReceivedByStaffId { get; private set; }
    public string ReceivedByName { get; private set; } = "";
    public string? HandedOverByUserId { get; private set; }
    public string HandedOverByName { get; private set; } = "";
    public DateTime HandedOverAtUtc { get; private set; }
    public string? Note { get; private set; }

    private StockHandover() { }

    public StockHandover(string code, Guid? branchId, Guid? requestId, Guid departmentId, string departmentName, Guid receivedByStaffId,
        string receivedByName, Actor handedOverBy, DateTime atUtc, string? note)
    {
        Code = Guard.NotEmpty(code, "Code", 20);
        BranchId = branchId;
        StockRequestId = requestId;
        DepartmentId = departmentId;
        DepartmentName = Guard.NotEmpty(departmentName, "Department", 100);
        ReceivedByStaffId = receivedByStaffId;
        ReceivedByName = Guard.NotEmpty(receivedByName, "Receiving staff member", 150);
        HandedOverByUserId = handedOverBy.UserId;
        HandedOverByName = handedOverBy.Name;
        HandedOverAtUtc = atUtc;
        Note = Guard.Optional(note, "Note", 500);
    }
}
