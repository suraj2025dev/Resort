using GodValley.Domain.Common;

namespace GodValley.Domain.Staff;

/// <summary>
/// A back-office role (for example Waiter) and the features its users may open or use. Logins are linked to it by name.
/// </summary>
public class StaffRole : AggregateRoot
{
    public string Name { get; private set; } = "";
    public string? Description { get; private set; }
    /// <summary>Keys of the allowed features.</summary>
    public List<string> Permissions { get; private set; } = [];
    /// <summary>Came with the system: its access can be changed (except Admin's) but it can't be renamed or deleted.</summary>
    public bool IsBuiltIn { get; private set; }

    private StaffRole() { }

    public StaffRole(string name, string? description, IEnumerable<string> permissions, bool isBuiltIn = false)
    {
        IsBuiltIn = false;
        Update(name, description, permissions);
        IsBuiltIn = isBuiltIn;
    }

    public void Update(string name, string? description, IEnumerable<string> permissions)
    {
        name = Guard.NotEmpty(name, "Role name", 50);
        if (IsBuiltIn && name != Name) throw new DomainException($"{Name} is a built-in role and can't be renamed.");
        Name = name;
        Description = Guard.Optional(description, "Description", 300);
        Permissions = permissions.Distinct().Order(StringComparer.Ordinal).ToList();
    }
}
