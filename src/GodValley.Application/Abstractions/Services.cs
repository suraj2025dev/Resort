namespace GodValley.Application.Abstractions;

public interface IClock
{
    DateTime UtcNow { get; }
    /// <summary>Current time at the resort (Asia/Kathmandu).</summary>
    DateTime LocalNow { get; }
    DateOnly Today { get; }
    DateTime ToLocal(DateTime utc);
}

/// <summary>Generates human-friendly sequential codes such as GVR000123.</summary>
public interface ICodeGenerator
{
    Task<string> NextAsync(string prefix, int digits = 6, CancellationToken cancellationToken = default);
}

/// <summary>Creates and checks the private "view your booking" links sent to guests.</summary>
public interface IBookingLinks
{
    /// <summary>Absolute link that opens the booking without asking for the email again.</summary>
    string ViewUrl(string bookingCode);
    bool IsValid(string bookingCode, string? token);
}

public interface IEmailService
{
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default);
}

public interface IFileStorage
{
    /// <summary>Saves an uploaded file and returns its public URL path (for example /uploads/rooms/abc.jpg).</summary>
    Task<string> SaveAsync(Stream content, string originalFileName, string folder, CancellationToken cancellationToken = default);
    Task DeleteAsync(string? url);
}

public interface ICurrentUser
{
    string? UserId { get; }
    string? UserName { get; }
    string? DisplayName { get; }
    bool IsInRole(string role);
}

public interface IIdentityService
{
    Task<IdentityResultDto> CreateUserAsync(string userName, string email, string password, string fullName, string? phone,
        string role, CancellationToken cancellationToken = default);
    Task<IdentityResultDto> ResetPasswordAsync(string userId, string newPassword);
    Task<IdentityResultDto> ChangePasswordAsync(string userId, string currentPassword, string newPassword);
    Task<IdentityResultDto> SetLockedOutAsync(string userId, bool lockedOut);
    Task<UserProfileDto?> GetProfileAsync(string userId);
    Task<IdentityResultDto> UpdateProfileAsync(string userId, string fullName, string? phone, string? address, string? country, string? city, string? zipCode);
    Task<IReadOnlyList<UserProfileDto>> ListUsersInRoleAsync(string role);
}

public sealed record IdentityResultDto(bool Succeeded, string? UserId, IReadOnlyList<string> Errors)
{
    public static IdentityResultDto Ok(string? userId = null) => new(true, userId, []);
    public static IdentityResultDto Fail(params string[] errors) => new(false, null, errors);
}

public sealed record UserProfileDto(string UserId, string UserName, string Email, string FullName, string? Phone,
    string? Address, string? Country, string? City, string? ZipCode, DateTime CreatedAtUtc, bool IsLockedOut);

public static class Roles
{
    public const string Admin = "Admin";
    public const string Staff = "Staff";
    public const string Customer = "Customer";
    public const string Backoffice = Admin + "," + Staff;
}
