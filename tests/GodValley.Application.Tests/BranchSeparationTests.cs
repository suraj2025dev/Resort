using GodValley.Application.Abstractions;
using GodValley.Application.Features.Branches;
using GodValley.Domain.Audit;
using GodValley.Domain.Common;
using GodValley.Domain.Inventory;
using GodValley.Domain.Restaurant;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Tests;

/// <summary>Staff work for one branch only. These run without a database: nothing gets as far as connecting.</summary>
public class BranchSeparationTests
{
    private static readonly Guid Dharan = Guid.NewGuid();
    private static readonly Guid Pokhara = Guid.NewGuid();

    private sealed class FakeUser(bool limited, Guid? branchId) : ICurrentUser
    {
        public string? UserId => "u1";
        public string? UserName => "user";
        public string? DisplayName => "User";
        public bool IsInRole(string role) => false;
        public bool Can(string permission) => true;
        public bool IsBranchLimited => limited;
        public Guid? BranchId => branchId;
    }

    private static AppDbContext Context(ICurrentUser? user) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=127.0.0.1;Port=1;Database=none;Timeout=1").Options, user);

    private static DiningTable Table(Guid? branchId)
    {
        var table = new DiningTable("Table 1", "T1", 4);
        table.SetBranch(branchId);
        return table;
    }

    [Fact]
    public void Every_record_of_a_branch_is_filtered()
    {
        using var db = Context(null);
        var unfiltered = db.Model.GetEntityTypes()
            .Where(t => typeof(IBranchOwned).IsAssignableFrom(t.ClrType) || t.ClrType == typeof(ActivityLogEntry))
            .Where(t => t.GetDeclaredQueryFilters().Count == 0).Select(t => t.ClrType.Name);
        Assert.Empty(unfiltered);
    }

    [Fact]
    public async Task Staff_cannot_add_a_record_to_another_branch()
    {
        await using var db = Context(new FakeUser(true, Dharan));
        db.Add(Table(Pokhara));
        var ex = await Assert.ThrowsAsync<DomainException>(() => db.SaveChangesAsync());
        Assert.Equal(BranchService.OtherBranch, ex.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Staff_cannot_move_a_record_between_branches(bool toOwn)
    {
        await using var db = Context(new FakeUser(true, Dharan));
        var item = new InventoryItem("RICE", "Rice", Guid.NewGuid(), 1, null);
        item.SetBranch(toOwn ? Pokhara : Dharan);
        db.Attach(item);
        item.SetBranch(toOwn ? Dharan : Pokhara);
        await Assert.ThrowsAsync<DomainException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Staff_cannot_delete_a_record_of_another_branch()
    {
        await using var db = Context(new FakeUser(true, Dharan));
        var table = Table(Pokhara);
        db.Attach(table);
        db.Remove(table);
        await Assert.ThrowsAsync<DomainException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Staff_without_a_branch_are_told_to_ask_for_one()
    {
        await using var db = Context(new FakeUser(true, null));
        db.Add(Table(null));
        var ex = await Assert.ThrowsAsync<DomainException>(() => db.SaveChangesAsync());
        Assert.Equal(BranchService.NoBranch, ex.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Own_branch_and_the_administrator_get_through_to_the_database(bool limited)
    {
        await using var db = Context(new FakeUser(limited, Dharan));
        db.Add(Table(limited ? Dharan : Pokhara));
        var ex = await Record.ExceptionAsync(() => db.SaveChangesAsync());
        Assert.NotNull(ex); // there is no database to reach
        Assert.IsNotType<DomainException>(ex);
    }
}
