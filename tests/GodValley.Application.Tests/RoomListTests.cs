using GodValley.Application.Features.Rooms;
using GodValley.Domain.Rooms;
using GodValley.Domain.Staff;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Tests;

public class RoomListTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    [Fact]
    public async Task Rooms_can_be_listed_for_one_branch()
    {
        var (dharan, pokhara) = (new Branch("Dharan", "DHR"), new Branch("Pokhara", "PKR"));
        await resort.Do(async (AppDbContext db) => { db.AddRange(dharan, pokhara); await db.SaveChangesAsync(); });
        var (a, b) = (await RoomAtAsync(dharan.Id), await RoomAtAsync(pokhara.Id));
        await resort.BookAsync(a, resort.Today, resort.Today.AddDays(1));
        await resort.BookAsync(b, resort.Today, resort.Today.AddDays(1));

        foreach (var view in new[] { "all", "booked" })
        {
            Assert.Equal([a], await ListAsync(view, dharan.Id));
            Assert.Equal([b], await ListAsync(view, pokhara.Id));
            var every = await ListAsync(view, null);
            Assert.Contains(a, every);
            Assert.Contains(b, every);
        }
    }

    private async Task<List<Guid>> ListAsync(string view, Guid? branch) =>
        (await resort.Do((RoomService s) => s.ListUnitsAsync(view, null, branch))).Select(r => r.UnitId).ToList();

    private async Task<Guid> RoomAtAsync(Guid branch)
    {
        var id = await resort.AddRoomAsync();
        await resort.Do((AppDbContext db) => db.Set<RoomUnit>().Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.BranchId, branch)));
        return id;
    }
}
