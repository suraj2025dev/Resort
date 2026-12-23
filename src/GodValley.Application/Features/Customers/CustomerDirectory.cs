using GodValley.Application.Abstractions;

namespace GodValley.Application.Features.Customers;

/// <summary>A customer who registered on the website. Customers belong to the whole resort, not to a branch.</summary>
public sealed record CustomerDto(string UserId, string Code, string FullName, string? Phone, string? Email, string? Address, string? Country,
    string? City, string? ZipCode, bool IsBlocked);

/// <summary>
/// Finds registered customers for staff who take a booking or an order by phone or at the counter. It only gives the account's
/// contact details, never bookings or bills, so staff of every branch can use it.
/// </summary>
public interface ICustomerDirectory
{
    /// <summary>The permissions that let someone look customers up: any work that ends in a booking, an order or a bill.</summary>
    static readonly string[] AnyOf =
        [Permissions.BookingsManage, Permissions.TablesManage, Permissions.OrdersCreate, Permissions.BillingTake, Permissions.CustomersManage];

    /// <summary>Customers with this customer code or contact number. Phone numbers are not verified, so several can share one.</summary>
    Task<IReadOnlyList<CustomerDto>> FindAsync(string? codeOrPhone, CancellationToken ct = default);

    /// <summary>The customer with this login, or null when the login is not a customer's.</summary>
    Task<CustomerDto?> GetAsync(string? userId, CancellationToken ct = default);
}

/// <summary>What staff typed to find a customer: a customer code or the end of a phone number.</summary>
public sealed record CustomerSearch(string? Code, string? PhoneEnding)
{
    public const string CodePrefix = "GVC";
    private const int CodeDigits = 6;
    private const int MinPhoneDigits = 7;
    /// <summary>Length of a Nepali mobile number. Anything before it is a country code, which people write in different ways.</summary>
    private const int PhoneDigits = 10;

    /// <summary>
    /// Reads "GVC000012", "gvc 12" and "12" as a code, and "9801234567", "+977 980-1234567" and "01-4123456" as a phone number.
    /// Null when it is neither. A phone number has to be nearly complete, so customers can't be listed by typing a few digits.
    /// </summary>
    public static CustomerSearch? Parse(string? text)
    {
        var t = (text ?? "").Trim().TrimStart('#').ToUpperInvariant();
        var hasPrefix = t.StartsWith(CodePrefix, StringComparison.Ordinal);
        if (hasPrefix) t = t[CodePrefix.Length..];
        if (t.Any(c => !char.IsAsciiDigit(c) && !" +-().".Contains(c))) return null;
        var number = string.Concat(t.Where(char.IsAsciiDigit)).TrimStart('0');
        if (number.Length == 0) return null;
        if (hasPrefix || number.Length < MinPhoneDigits) return new CustomerSearch(CodePrefix + number.PadLeft(CodeDigits, '0'), null);
        return new CustomerSearch(null, number.Length > PhoneDigits ? number[^PhoneDigits..] : number);
    }
}
