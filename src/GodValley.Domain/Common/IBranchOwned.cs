namespace GodValley.Domain.Common;

/// <summary>
/// A record that belongs to one branch. Staff only see and change the records of their own branch; the persistence layer
/// enforces it for every query and save. Null while the resort has no branches.
/// </summary>
public interface IBranchOwned
{
    Guid? BranchId { get; }
}
