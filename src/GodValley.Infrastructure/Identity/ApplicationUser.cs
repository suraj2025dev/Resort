using Microsoft.AspNetCore.Identity;

namespace GodValley.Infrastructure.Identity;

public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = "";
    public string? Address { get; set; }
    public string? Country { get; set; }
    public string? City { get; set; }
    public string? ZipCode { get; set; }
    /// <summary>Number a website customer gives to staff, for example GVC000012. Null for staff logins.</summary>
    public string? CustomerCode { get; set; }
    /// <summary>The digits of <see cref="IdentityUser{TKey}.PhoneNumber"/>, kept by the database so numbers match however they were typed.</summary>
    public string? PhoneDigits { get; private set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
