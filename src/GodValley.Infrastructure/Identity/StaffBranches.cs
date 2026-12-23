using GodValley.Application.Abstractions;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GodValley.Infrastructure.Identity;

/// <summary>Keeps every login's branch in memory. Loaded at start-up and again whenever staff or branches are saved.</summary>
public class StaffBranches(IServiceScopeFactory scopes) : IStaffBranches
{
    private volatile State state = new(false, new Dictionary<string, Guid?>());

    private sealed record State(bool InUse, IReadOnlyDictionary<string, Guid?> Branches);

    public bool InUse => state.InUse;

    public Guid? BranchOf(string? userId) => userId is not null && state.Branches.TryGetValue(userId, out var id) ? id : null;

    public async Task ReloadAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Everyone's branch, whoever is signed in while this runs.
        var staff = await db.StaffMembers.IgnoreQueryFilters().AsNoTracking().Where(s => s.UserId != null)
            .Select(s => new { s.UserId, s.BranchId }).ToListAsync(ct);
        state = new State(await db.Branches.AnyAsync(b => b.IsActive, ct),
            staff.GroupBy(s => s.UserId!).ToDictionary(g => g.Key, g => g.First().BranchId));
    }
}
