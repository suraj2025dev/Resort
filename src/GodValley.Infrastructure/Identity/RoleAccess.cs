using GodValley.Application.Abstractions;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GodValley.Infrastructure.Identity;

/// <summary>Keeps every role's permissions and everyone's extra and revoked permissions in memory. Loaded at start-up and again whenever they are saved.</summary>
public class RoleAccess(IServiceScopeFactory scopes) : IRoleAccess
{
    private volatile IReadOnlyDictionary<string, HashSet<string>> roles = new Dictionary<string, HashSet<string>>();
    private volatile IReadOnlyDictionary<string, Personal> people = new Dictionary<string, Personal>();

    private sealed record Personal(HashSet<string> Extra, HashSet<string> Revoked);

    public IReadOnlyCollection<string> StaffRoles => roles.Keys.ToList();

    public IReadOnlyCollection<string> PermissionsOf(string role) => roles.TryGetValue(role, out var p) ? p : [];

    public bool Allows(IEnumerable<string> userRoles, string permission)
    {
        var map = roles;
        return userRoles.Any(r => map.TryGetValue(r, out var p) &&
                                  (permission == Permissions.Backoffice || r == Roles.Admin || p.Contains(permission)));
    }

    public bool Allows(string? userId, IEnumerable<string> userRoles, string permission)
    {
        var held = userRoles.ToList();
        if (userId is null || held.Contains(Roles.Admin) || !people.TryGetValue(userId, out var own)) return Allows(held, permission);
        if (own.Revoked.Contains(permission)) return false;
        return Allows(held, permission) || (own.Extra.Contains(permission) && Allows(held, Permissions.Backoffice));
    }

    public IReadOnlyCollection<string> UsersWithExtra(string permission) =>
        people.Where(e => e.Value.Extra.Contains(permission)).Select(e => e.Key).ToList();

    public IReadOnlyCollection<string> UsersWithRevoked(string permission) =>
        people.Where(e => e.Value.Revoked.Contains(permission)).Select(e => e.Key).ToList();

    public async Task ReloadAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var byRole = await db.StaffRoles.AsNoTracking().ToListAsync(ct);
        // Everyone's, whichever branch the person who is signed in while this runs works for.
        var byUser = await db.StaffMembers.IgnoreQueryFilters().AsNoTracking().Where(s => s.UserId != null && (s.ExtraPermissions.Count > 0 || s.RevokedPermissions.Count > 0))
            .Select(s => new { s.UserId, s.ExtraPermissions, s.RevokedPermissions }).ToListAsync(ct);
        Load(byRole.Select(r => (r.Name, r.Permissions.AsEnumerable())),
            byUser.Select(s => (s.UserId!, s.ExtraPermissions.AsEnumerable(), s.RevokedPermissions.AsEnumerable())));
    }

    public void Load(IEnumerable<(string Role, IEnumerable<string> Permissions)> byRole,
        IEnumerable<(string UserId, IEnumerable<string> Extra, IEnumerable<string> Revoked)> byUser)
    {
        roles = byRole.ToDictionary(r => r.Role, r => r.Permissions.ToHashSet());
        // Extras are stored without what the role had at the time, so what they need is added back here in case the role loses it.
        // What needs a revoked feature goes with it, also when the role gains it later.
        people = byUser.GroupBy(u => u.UserId).ToDictionary(g => g.Key, g =>
        {
            var revoked = Permissions.WithDependents(g.SelectMany(u => u.Revoked)).ToHashSet();
            return new Personal(Permissions.Normalize(g.SelectMany(u => u.Extra)).Except(revoked).ToHashSet(), revoked);
        });
    }
}
