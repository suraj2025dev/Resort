using GodValley.Domain.Bookings;
using GodValley.Domain.Common;

namespace GodValley.Domain.Billing;

/// <summary>A tax invoice issued when a guest pays, either for a resort stay or for a restaurant order.</summary>
public class Invoice : AggregateRoot, IBranchOwned
{
    private readonly List<InvoiceLine> _lines = [];
    private readonly List<InvoiceCharge> _charges = [];

    public string InvoiceNumber { get; private set; } = "";
    public InvoiceKind Kind { get; private set; }
    public Guid? BookingId { get; private set; }
    public Guid? FoodOrderId { get; private set; }
    /// <summary>The branch of the booking or order it settles.</summary>
    public Guid? BranchId { get; private set; }
    public string? BranchName { get; private set; }
    public string Reference { get; private set; } = "";
    public ContactDetails BillTo { get; private set; } = null!;
    /// <summary>The registered customer billed, if any.</summary>
    public string? CustomerUserId { get; private set; }
    public string? CustomerCode { get; private set; }
    public DateTime IssuedAtUtc { get; private set; }
    public string? IssuedBy { get; private set; }
    public string? Remarks { get; private set; }

    public decimal DiscountPercent { get; private set; }
    public decimal ServiceChargeRate { get; private set; }
    public decimal VatRate { get; private set; }
    public decimal Subtotal { get; private set; }
    public decimal AdditionalChargesTotal { get; private set; }
    public decimal Discount { get; private set; }
    public decimal ServiceCharge { get; private set; }
    public decimal Vat { get; private set; }
    public decimal GrandTotal { get; private set; }
    public decimal AdvancePaid { get; private set; }
    public decimal AmountDue => Math.Max(0, GrandTotal - AdvancePaid);

    public PaymentMethod PaymentMethod { get; private set; }
    public decimal AmountTendered { get; private set; }
    public decimal ChangeReturned { get; private set; }
    public InvoiceStatus Status { get; private set; }
    public string? VoidReason { get; private set; }

    public IReadOnlyCollection<InvoiceLine> Lines => _lines;
    public IReadOnlyCollection<InvoiceCharge> Charges => _charges;

    private Invoice() { }

    public static Invoice Draft(string invoiceNumber, InvoiceKind kind, string reference, ContactDetails billTo, TaxPolicy taxPolicy,
        Guid? bookingId = null, Guid? foodOrderId = null) =>
        new()
        {
            InvoiceNumber = Guard.NotEmpty(invoiceNumber, "Invoice number", 30),
            Kind = kind,
            Reference = reference,
            BillTo = billTo,
            BookingId = bookingId,
            FoodOrderId = foodOrderId,
            ServiceChargeRate = taxPolicy.ServiceChargeRate,
            VatRate = taxPolicy.VatRate,
            Status = InvoiceStatus.Draft,
        };

    public void SetBranch(Guid? branchId, string? branchName)
    {
        BranchId = branchId;
        BranchName = Guard.Optional(branchName, "Branch", 100);
    }

    public void SetCustomer(string? userId, string? code)
    {
        EnsureDraft();
        CustomerUserId = userId;
        CustomerCode = Guard.Optional(code, "Customer code", 30);
    }

    public void AddLine(string section, string particular, decimal quantity, decimal rate)
    {
        EnsureDraft();
        if (quantity <= 0) throw new DomainException("Quantity must be greater than zero.");
        Guard.NotNegative(rate, "Rate");
        _lines.Add(new InvoiceLine(Id, section, Guard.NotEmpty(particular, "Particular", 300), quantity, rate));
        Recalculate();
    }

    public void AddCharge(string description, decimal amount)
    {
        EnsureDraft();
        if (amount <= 0) throw new DomainException("Additional charge must be greater than zero.");
        _charges.Add(new InvoiceCharge(Id, Guard.NotEmpty(description, "Charge description", 200), amount));
        Recalculate();
    }

    public void SetDiscount(decimal percent)
    {
        EnsureDraft();
        if (percent is < 0 or > 100) throw new DomainException("Discount must be between 0 and 100 percent.");
        DiscountPercent = percent;
        Recalculate();
    }

    public void SetAdvancePaid(decimal amount)
    {
        EnsureDraft();
        AdvancePaid = Guard.NotNegative(amount, "Advance");
    }

    public void SetRemarks(string? remarks) => Remarks = Guard.Optional(remarks, "Remarks", 1000);

    public void Pay(PaymentMethod method, decimal tendered, string? issuedBy, DateTime nowUtc)
    {
        EnsureDraft();
        if (_lines.Count == 0) throw new DomainException("An invoice needs at least one line.");
        if (method == PaymentMethod.PayAtResort) throw new DomainException("Choose how the guest is paying.");
        if (method == PaymentMethod.Cash && tendered < AmountDue)
            throw new DomainException($"Cash tendered must be at least NPR {AmountDue:N2}.");
        PaymentMethod = method;
        AmountTendered = method == PaymentMethod.Cash ? tendered : AmountDue;
        ChangeReturned = method == PaymentMethod.Cash ? tendered - AmountDue : 0;
        IssuedBy = issuedBy;
        IssuedAtUtc = nowUtc;
        Status = InvoiceStatus.Paid;
        Raise(new InvoicePaid(Id, InvoiceNumber, Kind, BookingId, FoodOrderId));
    }

    public void Void(string reason)
    {
        if (Status != InvoiceStatus.Paid) throw new DomainException("Only paid invoices can be voided.");
        VoidReason = Guard.NotEmpty(reason, "Reason", 300);
        Status = InvoiceStatus.Void;
    }

    private void Recalculate()
    {
        var breakdown = new TaxPolicy(ServiceChargeRate, VatRate)
            .Calculate(_lines.Sum(l => l.Total), DiscountPercent, _charges.Sum(c => c.Amount));
        Subtotal = breakdown.Subtotal;
        AdditionalChargesTotal = breakdown.AdditionalCharges;
        Discount = breakdown.Discount;
        ServiceCharge = breakdown.ServiceCharge;
        Vat = breakdown.Vat;
        GrandTotal = breakdown.GrandTotal;
    }

    private void EnsureDraft()
    {
        if (Status != InvoiceStatus.Draft) throw new DomainException("This invoice has already been issued.");
    }
}

public class InvoiceLine : Entity
{
    public Guid InvoiceId { get; private set; }
    public string Section { get; private set; } = "";
    public string Particular { get; private set; } = "";
    public decimal Quantity { get; private set; }
    public decimal Rate { get; private set; }
    public decimal Total { get; private set; }

    private InvoiceLine() { }

    internal InvoiceLine(Guid invoiceId, string section, string particular, decimal quantity, decimal rate)
    {
        InvoiceId = invoiceId;
        Section = section;
        Particular = particular;
        Quantity = quantity;
        Rate = rate;
        Total = Math.Round(quantity * rate, 2);
    }
}

public class InvoiceCharge : Entity
{
    public Guid InvoiceId { get; private set; }
    public string Description { get; private set; } = "";
    public decimal Amount { get; private set; }

    private InvoiceCharge() { }

    internal InvoiceCharge(Guid invoiceId, string description, decimal amount)
    {
        InvoiceId = invoiceId;
        Description = description;
        Amount = amount;
    }
}

public enum InvoiceKind { Resort = 0, Restaurant = 1 }

public enum InvoiceStatus { Draft = 0, Paid = 1, Void = 2 }

public sealed record InvoicePaid(Guid InvoiceId, string InvoiceNumber, InvoiceKind Kind, Guid? BookingId, Guid? FoodOrderId) : DomainEvent;
