using GodValley.Domain.Common;

namespace GodValley.Domain.Staff;

public class Branch : AggregateRoot
{
    public string Title { get; private set; } = "";
    public string? Address { get; private set; }
    public bool IsActive { get; private set; } = true;

    private Branch() { }
    public Branch(string title, string? address, bool isActive = true) => Update(title, address, isActive);

    public void Update(string title, string? address, bool isActive)
    {
        Title = Guard.NotEmpty(title, "Branch title", 100);
        Address = Guard.Optional(address, "Address", 300);
        IsActive = isActive;
    }
}

public class Department : AggregateRoot
{
    public string Title { get; private set; } = "";
    public string Code { get; private set; } = "";

    private Department() { }
    public Department(string title, string code) => Update(title, code);

    public void Update(string title, string code)
    {
        Title = Guard.NotEmpty(title, "Department title", 100);
        Code = Guard.NotEmpty(code, "Short code", 20).ToUpperInvariant();
    }
}

public class Designation : AggregateRoot
{
    public string Title { get; private set; } = "";
    public string Code { get; private set; } = "";
    public Guid? BranchId { get; private set; }
    public Guid? DepartmentId { get; private set; }

    private Designation() { }
    public Designation(string title, string code, Guid? branchId, Guid? departmentId) => Update(title, code, branchId, departmentId);

    public void Update(string title, string code, Guid? branchId, Guid? departmentId)
    {
        Title = Guard.NotEmpty(title, "Designation title", 100);
        Code = Guard.NotEmpty(code, "Short code", 20).ToUpperInvariant();
        BranchId = branchId;
        DepartmentId = departmentId;
    }
}
