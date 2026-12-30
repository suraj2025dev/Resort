using GodValley.Domain.Common;

namespace GodValley.Domain.Restaurant;

/// <summary>A restaurant table reservation for a date and time.</summary>
public class TableReservation : AggregateRoot, IBranchOwned
{
    /// <summary>How long a reservation holds a table.</summary>
    public static readonly TimeSpan SlotLength = TimeSpan.FromHours(2);

    public string Code { get; private set; } = "";
    public ContactDetails Guest { get; private set; } = null!;
    public string? CustomerUserId { get; private set; }
    /// <summary>Code of the registered customer this is for, for example GVC000012.</summary>
    public string? CustomerCode { get; private set; }
    public DateOnly Date { get; private set; }
    public TimeOnly Time { get; private set; }
    public int Guests { get; private set; }
    public Guid? TableId { get; private set; }
    public string? TableTitle { get; private set; }
    public string? SpecialRequest { get; private set; }
    /// <summary>The branch and its name when it was booked. Empty while the resort has no branches.</summary>
    public Guid? BranchId { get; private set; }
    public string? BranchName { get; private set; }
    public TableReservationStatus Status { get; private set; } = TableReservationStatus.Pending;
    public string? CancellationReason { get; private set; }

    private TableReservation() { }

    public static TableReservation Create(string code, ContactDetails guest, DateOnly date, TimeOnly time, int guests,
        DiningTable table, string? specialRequest, string? customerUserId, DateTime nowLocal, bool confirmed)
    {
        if (date.ToDateTime(time) < nowLocal) throw new DomainException("Reservation time cannot be in the past.");
        Guard.Positive(guests, "Guests");
        if (guests > table.Capacity) throw new DomainException($"{table.Title} seats at most {table.Capacity} guests.");
        var reservation = new TableReservation
        {
            Code = Guard.NotEmpty(code, "Code", 30),
            Guest = guest,
            Date = date,
            Time = time,
            Guests = guests,
            TableId = table.Id,
            TableTitle = table.Title,
            SpecialRequest = Guard.Optional(specialRequest, "Special request", 2000),
            CustomerUserId = customerUserId,
            Status = confirmed ? TableReservationStatus.Confirmed : TableReservationStatus.Pending,
        };
        return reservation;
    }

    public bool IsActive => Status is TableReservationStatus.Pending or TableReservationStatus.Confirmed;

    /// <summary>Whether nobody else can have the table for this time. Guests who arrived are sitting at it.</summary>
    public bool HoldsTable => IsActive || Status == TableReservationStatus.Arrived;

    public bool Overlaps(DateOnly date, TimeOnly time) =>
        HoldsTable && Date == date && Math.Abs((Time.ToTimeSpan() - time.ToTimeSpan()).TotalMinutes) < SlotLength.TotalMinutes;

    public void SetCustomerCode(string? code) => CustomerCode = Guard.Optional(code, "Customer code", 30);

    /// <summary>Shows the reservation in a customer's account, or takes it out again (null).</summary>
    public void SetAccount(string? userId, string? code)
    {
        if (userId is not null && CustomerUserId is not null && CustomerUserId != userId)
            throw new DomainException("This reservation already belongs to another account.");
        CustomerUserId = userId;
        SetCustomerCode(code);
    }

    public void SetBranch(Guid branchId, string branchName)
    {
        BranchId = branchId;
        BranchName = Guard.NotEmpty(branchName, "Branch", 100);
    }

    public void Confirm()
    {
        if (Status != TableReservationStatus.Pending) throw new DomainException("Only pending reservations can be confirmed.");
        Status = TableReservationStatus.Confirmed;
    }

    public void MarkArrived()
    {
        if (!IsActive) throw new DomainException("This reservation is closed.");
        Status = TableReservationStatus.Arrived;
    }

    public void MarkNoShow()
    {
        if (!IsActive) throw new DomainException("This reservation is closed.");
        Status = TableReservationStatus.NoShow;
    }

    public void Cancel(string reason)
    {
        if (!IsActive) throw new DomainException("This reservation is already closed.");
        CancellationReason = Guard.NotEmpty(reason, "Reason", 200);
        Status = TableReservationStatus.Cancelled;
    }
}

public enum TableReservationStatus { Pending = 0, Confirmed = 1, Arrived = 2, Cancelled = 3, NoShow = 4 }
