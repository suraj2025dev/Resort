using GodValley.Domain.Common;

namespace GodValley.Domain.Staff;

/// <summary>An employee of the resort. Staff with a login are linked to an identity user.</summary>
public class StaffMember : AggregateRoot, IBranchOwned
{
    public string Code { get; private set; } = "";
    public string FullName { get; private set; } = "";
    public string Email { get; private set; } = "";
    public string Phone { get; private set; } = "";
    public string? AlternatePhone { get; private set; }
    public Gender Gender { get; private set; }
    public MaritalStatus MaritalStatus { get; private set; }
    public string? BloodGroup { get; private set; }
    public DateOnly? DateOfBirth { get; private set; }
    public string? CitizenshipNumber { get; private set; }
    public string? PassportNumber { get; private set; }
    public string? DrivingLicenceNumber { get; private set; }
    public string? CurrentAddress { get; private set; }
    public string? PermanentAddress { get; private set; }
    public string? Photo { get; private set; }
    public string? Bio { get; private set; }
    public List<StaffExperience> Experience { get; private set; } = [];
    public List<StaffEducation> Education { get; private set; } = [];

    public Guid? BranchId { get; private set; }
    public Guid? DepartmentId { get; private set; }
    public Guid? DesignationId { get; private set; }
    public Guid? SupervisorId { get; private set; }
    public DateOnly JoinDate { get; private set; }
    public EmploymentStatus EmploymentStatus { get; private set; }
    public decimal? MonthlySalary { get; private set; }

    public string? UserId { get; private set; }
    public string? UserName { get; private set; }
    /// <summary>Keys of features this person may use on top of their role.</summary>
    public List<string> ExtraPermissions { get; private set; } = [];
    /// <summary>Keys of features this person may not use although their role includes them.</summary>
    public List<string> RevokedPermissions { get; private set; } = [];

    public Branch? Branch { get; private set; }
    public Department? Department { get; private set; }
    public Designation? Designation { get; private set; }

    private StaffMember() { }

    public StaffMember(string code, string fullName, string email, string phone, DateOnly joinDate)
    {
        Code = Guard.NotEmpty(code, "Staff code", 20);
        UpdateContact(fullName, email, phone);
        UpdateOfficial(null, null, null, null, joinDate, EmploymentStatus.FullTime, null);
    }

    /// <summary>What the resort enters to open the account: who the person is and how to reach them.</summary>
    public void UpdateContact(string fullName, string email, string phone)
    {
        FullName = Guard.NotEmpty(fullName, "Full name", 150);
        Email = Guard.NotEmpty(email, "Email", 200);
        if (!Email.Contains('@')) throw new DomainException("Email address is not valid.");
        Phone = Guard.NotEmpty(phone, "Contact", 30);
    }

    /// <summary>What the staff member fills in themselves.</summary>
    public void UpdateProfile(string? alternatePhone, Gender gender, MaritalStatus maritalStatus, string? bloodGroup, DateOnly? dateOfBirth,
        string? citizenshipNumber, string? passportNumber, string? drivingLicenceNumber, string? currentAddress, string? permanentAddress, string? bio,
        IEnumerable<StaffExperience> experience, IEnumerable<StaffEducation> education)
    {
        AlternatePhone = Guard.Optional(alternatePhone, "Alternative contact", 30);
        Gender = gender;
        MaritalStatus = maritalStatus;
        BloodGroup = Guard.Optional(bloodGroup, "Blood group", 5);
        DateOfBirth = dateOfBirth;
        CitizenshipNumber = Guard.Optional(citizenshipNumber, "Citizenship number", 50);
        PassportNumber = Guard.Optional(passportNumber, "Passport number", 50);
        DrivingLicenceNumber = Guard.Optional(drivingLicenceNumber, "Driving licence number", 50);
        CurrentAddress = Guard.Optional(currentAddress, "Current address", 300);
        PermanentAddress = Guard.Optional(permanentAddress, "Permanent address", 300);
        Bio = Guard.Optional(bio, "About", 4000);
        Experience = experience.OrderByDescending(e => e.From).ToList();
        Education = education.OrderByDescending(e => e.From).ToList();
        if (Experience.Count > 20 || Education.Count > 20) throw new DomainException("Add at most 20 lines of experience and of education.");
    }

    public void UpdateOfficial(Guid? branchId, Guid? departmentId, Guid? designationId, Guid? supervisorId, DateOnly joinDate,
        EmploymentStatus status, decimal? monthlySalary)
    {
        if (supervisorId.HasValue && supervisorId == Id) throw new DomainException("A staff member cannot supervise themselves.");
        BranchId = branchId;
        DepartmentId = departmentId;
        DesignationId = designationId;
        SupervisorId = supervisorId;
        JoinDate = joinDate;
        EmploymentStatus = status;
        MonthlySalary = monthlySalary is < 0 ? throw new DomainException("Salary cannot be negative.") : monthlySalary;
    }

    public void SetPhoto(string? photo) => Photo = photo;

    /// <summary>Sets what this person may do differently from their role: features on top of it, and features taken away from it.</summary>
    public void SetPersonalAccess(IEnumerable<string> extra, IEnumerable<string> revoked)
    {
        var taken = revoked.Distinct().Order(StringComparer.Ordinal).ToList();
        var given = extra.Distinct().Except(taken).Order(StringComparer.Ordinal).ToList();
        if (given.Count + taken.Count > 0 && UserId is null) throw new DomainException($"{FullName} has no login. Create one first.");
        if (!given.SequenceEqual(ExtraPermissions)) ExtraPermissions = given;
        if (!taken.SequenceEqual(RevokedPermissions)) RevokedPermissions = taken;
    }

    /// <summary>What the staff member still has to fill in. Everything else in the profile is optional.</summary>
    public IReadOnlyList<string> MissingProfileDetails() => new[]
    {
        Photo is null ? "picture" : null, DateOfBirth is null ? "date of birth" : null, Gender == Gender.Unspecified ? "gender" : null,
        CitizenshipNumber is null ? "citizenship number" : null, CurrentAddress is null ? "current address" : null,
    }.OfType<string>().ToList();

    public void LinkUser(string userId, string userName)
    {
        UserId = userId;
        UserName = userName;
    }
}

/// <summary>An earlier job. Without an end date the person still has it.</summary>
public sealed record StaffExperience
{
    public DateOnly From { get; }
    public DateOnly? To { get; }
    public string Designation { get; }
    public string Company { get; }
    public string? Details { get; }

    public StaffExperience(DateOnly from, DateOnly? to, string designation, string company, string? details)
    {
        if (to < from) throw new DomainException("Experience can't end before it starts.");
        From = from;
        To = to;
        Designation = Guard.NotEmpty(designation, "Designation in your experience", 100);
        Company = Guard.NotEmpty(company, "Company in your experience", 150);
        Details = Guard.Optional(details, "Details of your experience", 300);
    }

    public override string ToString() => $"{Designation}, {Company}";
}

/// <summary>A course of study. Without an end date it is still going on.</summary>
public sealed record StaffEducation
{
    public DateOnly From { get; }
    public DateOnly? To { get; }
    public string Course { get; }
    public string College { get; }

    public StaffEducation(DateOnly from, DateOnly? to, string course, string college)
    {
        if (to < from) throw new DomainException("Education can't end before it starts.");
        From = from;
        To = to;
        Course = Guard.NotEmpty(course, "Course in your education", 150);
        College = Guard.NotEmpty(college, "College in your education", 150);
    }

    public override string ToString() => $"{Course}, {College}";
}

public enum Gender { Unspecified = 0, Male = 1, Female = 2, Other = 3 }

public enum MaritalStatus { Unspecified = 0, Single = 1, Married = 2, Other = 3 }

public enum EmploymentStatus { FullTime = 0, PartTime = 1, Probation = 2, Contract = 3, Resigned = 4 }
