using System.Security.Cryptography;
using System.Text;
using GodValley.Application.Abstractions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace GodValley.Web.Services;

/// <summary>
/// Signs booking links with ASP.NET Core Data Protection, so a link in the confirmation email opens that one booking
/// without the guest typing their email, and nobody can forge a link for another booking number.
/// </summary>
public sealed class BookingLinks(IDataProtectionProvider protection, IConfiguration config) : IBookingLinks
{
    private readonly IDataProtector protector = protection.CreateProtector("GodValley.BookingLink.v1");

    private string BaseUrl => (config["Site:BaseUrl"] ?? "http://localhost:5063").TrimEnd('/');

    public string ViewUrl(string bookingCode) =>
        $"{BaseUrl}/my-booking?code={Uri.EscapeDataString(bookingCode)}&t={Uri.EscapeDataString(Token(bookingCode))}";

    public bool IsValid(string bookingCode, string? token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        try
        {
            var expected = Encoding.UTF8.GetBytes(bookingCode.Trim().ToUpperInvariant());
            var actual = protector.Unprotect(WebEncoders.Base64UrlDecode(token));
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return false;
        }
    }

    private string Token(string bookingCode) =>
        WebEncoders.Base64UrlEncode(protector.Protect(Encoding.UTF8.GetBytes(bookingCode.Trim().ToUpperInvariant())));
}
