using GodValley.Domain.Common;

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
    /// <summary>False while no mail server is set up: messages then don't reach anyone.</summary>
    bool IsConfigured { get; }
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default);
}

public interface IFileStorage
{
    /// <summary>Saves an uploaded file and returns its public URL path (for example /uploads/rooms/abc.jpg).</summary>
    Task<string> SaveAsync(Stream content, string originalFileName, string folder, CancellationToken cancellationToken = default);
    Task DeleteAsync(string? url);
}

/// <summary>
/// Photos and videos sent in chats. They are private: unlike <see cref="IFileStorage"/> nothing here has a public address, and
/// they are only handed out after checking who asks.
/// </summary>
public interface IChatFileStore
{
    /// <summary>Stores a photo or video after checking what the file really is and how big it is.</summary>
    Task<GodValley.Domain.Messaging.ChatFile> SaveAsync(Stream content, string originalFileName, CancellationToken cancellationToken = default);
    /// <summary>Full path of a stored file, or null when it is gone.</summary>
    string? PathOf(string key);
    void Delete(string key);
}

public interface ICurrentUser
{
    string? UserId { get; }
    string? UserName { get; }
    string? DisplayName { get; }
    bool IsInRole(string role);
    /// <summary>True when one of the user's roles has the permission or it was given to them personally, unless it was revoked from them (see <see cref="Permissions"/>).</summary>
    bool Can(string permission);
    /// <summary>
    /// True for staff who work for one branch only: everyone in the back office except the administrator, once the resort has
    /// branches. Guests and background work are not limited.
    /// </summary>
    bool IsBranchLimited { get; }
    /// <summary>The branch in the user's staff record, if any.</summary>
    Guid? BranchId { get; }
}

/// <summary>Which branch each login works for. Held in memory and refreshed when staff or branches are saved, so changes apply immediately.</summary>
public interface IStaffBranches
{
    /// <summary>False while there is no active branch: the resort is then one location and nobody is limited.</summary>
    bool InUse { get; }
    Guid? BranchOf(string? userId);
    Task ReloadAsync(CancellationToken ct = default);
}

public static class CurrentUserExtensions
{
    public static Actor ToActor(this ICurrentUser user) => new(user.UserId, user.DisplayName ?? user.UserName ?? "System");

    /// <summary>Stops the operation unless the user has one of the permissions.</summary>
    public static void Demand(this ICurrentUser user, string message, params string[] anyOf)
    {
        if (!anyOf.Any(user.Can)) throw new DomainException(message);
    }
}

public interface IIdentityService
{
    /// <summary>Creates a login. Without a password the person can't sign in until they have set one through a password link.</summary>
    Task<IdentityResultDto> CreateUserAsync(string userName, string email, string? password, string fullName, string? phone,
        string role, CancellationToken cancellationToken = default);
    /// <summary>Keeps the login in step with the name, email and phone in the staff record. Without an email the login keeps the one it has.</summary>
    Task<IdentityResultDto> UpdateLoginAsync(string userId, string userName, string? email, string fullName, string? phone);
    /// <summary>A one-time code for the page where the person chooses their own password.</summary>
    Task<string> CreatePasswordCodeAsync(string userId);
    Task<IdentityResultDto> ResetPasswordAsync(string userId, string newPassword);
    Task<IdentityResultDto> ChangePasswordAsync(string userId, string currentPassword, string newPassword);
    Task<IdentityResultDto> SetLockedOutAsync(string userId, bool lockedOut);
    /// <summary>The user's back-office role, if any.</summary>
    Task<string?> GetStaffRoleAsync(string userId);
    /// <summary>The back-office role of each of these users, for lists.</summary>
    Task<IReadOnlyDictionary<string, string>> GetStaffRolesAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default);
    /// <summary>Replaces the user's back-office role.</summary>
    Task<IdentityResultDto> SetStaffRoleAsync(string userId, string role);
    Task<IdentityResultDto> CreateRoleAsync(string name);
    /// <summary>Renames a role. Its users are asked to sign in again, because their sign-in carries the old name.</summary>
    Task<IdentityResultDto> RenameRoleAsync(string name, string newName);
    Task<IdentityResultDto> DeleteRoleAsync(string name);
    /// <summary>Users per role, for the given roles.</summary>
    Task<IReadOnlyDictionary<string, int>> CountUsersByRoleAsync();
    /// <summary>Ids of the users who can sign in and have any of the roles.</summary>
    Task<IReadOnlyList<string>> ListUserIdsInRolesAsync(IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);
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
    string? Address, string? Country, string? City, string? ZipCode, DateTime CreatedAtUtc, bool IsLockedOut)
{
    /// <summary>Only website customers have one.</summary>
    public string? CustomerCode { get; init; }
}
