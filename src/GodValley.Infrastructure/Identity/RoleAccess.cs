using GodValley.Application.Abstractions;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GodValley.Infrastructure.Identity;

/// <summary>Keeps every role's permissions in memory. Loaded at start-up and again whenever a role is saved.</summary>
public class RoleAccess(IServiceScopeFactory scopes) : IRoleAccess
{
    private volatile IReadOnlyDictionary<string, HashSet<string>> roles = new Dictionary<string, HashSet<string>>();

    public IReadOnlyCollection<string> StaffRoles => roles.Keys.ToList();

    public IReadOnlyCollection<string> PermissionsOf(string role) => roles.TryGetValue(role, out var p) ? p : [];

    public bool Allows(IEnumerable<string> userRoles, string permission)
    {
        var map = roles;
        return userRoles.Any(r => map.TryGetValue(r, out var p) &&
                                  (permission == Permissions.Backoffice || r == Roles.Admin || p.Contains(permission)));
    }

    public async Task ReloadAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        roles = await db.StaffRoles.AsNoTracking().ToDictionaryAsync(r => r.Name, r => r.Permissions.ToHashSet(), ct);
    }
}
