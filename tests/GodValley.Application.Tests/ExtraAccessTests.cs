using System.Reflection;
using GodValley.Application.Abstractions;
using GodValley.Application.Features.Notifications;
using GodValley.Application.Features.Staff;
using GodValley.Domain.Common;
using GodValley.Domain.Notifications;
using GodValley.Domain.Staff;
using GodValley.Infrastructure.Identity;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Tests;

/// <summary>Features given to one person on top of their role, or revoked from them.</summary>
public class ExtraAccessTests
{
    private static RoleAccess Access(params string[] extraOfAnna) => Access(extraOfAnna, []);

    private static RoleAccess Access(string[] extraOfAnna, string[] revokedFromAnna)
    {
        var access = new RoleAccess(null!);
        access.Load(Roles.BuiltIn.Select(r => (r.Name, r.Permissions.AsEnumerable())), [("anna", extraOfAnna.AsEnumerable(), revokedFromAnna.AsEnumerable())]);
        return access;
    }

    private sealed class FakeUser(IRoleAccess access, string id, string role) : ICurrentUser
    {
        public string? UserId => id;
        public string? UserName => id;
        public string? DisplayName => id;
        public bool IsInRole(string r) => r == role;
        public bool Can(string permission) => access.Allows(id, [role], permission);
        public bool IsBranchLimited => false;
        public Guid? BranchId => null;
    }

    private static StaffRoleService Service(IRoleAccess access, string id, string role) => new(null!, null!, access, null!, new FakeUser(access, id, role));

    [Fact]
    public void Only_the_person_gets_the_extra_feature_and_keeps_their_role()
    {
        var access = Access(Permissions.FinanceView);
        Assert.True(access.Allows("anna", [Roles.Waiter], Permissions.FinanceView));
        Assert.True(access.Allows("anna", [Roles.Waiter], Permissions.OrdersServe));
        Assert.False(access.Allows("anna", [Roles.Waiter], Permissions.SettingsManage));
        Assert.False(access.Allows("ben", [Roles.Waiter], Permissions.FinanceView));
        Assert.False(access.Allows([Roles.Waiter], Permissions.FinanceView));
        Assert.Equal(["anna"], access.UsersWithExtra(Permissions.FinanceView));
    }

    [Fact]
    public void Extras_need_a_staff_role()
    {
        var access = Access(Permissions.FinanceView);
        Assert.False(access.Allows("anna", [Roles.Customer], Permissions.FinanceView));
        Assert.False(access.Allows("anna", [], Permissions.FinanceView));
        Assert.False(access.Allows("anna", [Roles.Customer], Permissions.Backoffice));
    }

    [Fact]
    public void Revoking_affects_only_the_person_and_wins_over_role_and_extras()
    {
        var access = Access([Permissions.FinanceView], [Permissions.OrdersCreate, Permissions.FinanceView]);
        Assert.False(access.Allows("anna", [Roles.Waiter], Permissions.OrdersCreate));
        Assert.False(access.Allows("anna", [Roles.Waiter], Permissions.FinanceView));
        Assert.True(access.Allows("anna", [Roles.Waiter], Permissions.OrdersServe));
        Assert.True(access.Allows("anna", [Roles.Waiter], Permissions.Backoffice));
        Assert.True(access.Allows("ben", [Roles.Waiter], Permissions.OrdersCreate));
    }

    [Fact]
    public void Revoking_also_takes_what_needs_the_feature_but_nothing_from_admin()
    {
        var access = Access([], [Permissions.OrdersView]);
        Assert.False(access.Allows("anna", [Roles.Waiter], Permissions.OrdersServe));
        Assert.True(access.Allows("anna", [Roles.Waiter], Permissions.TablesManage));
        Assert.True(access.Allows("anna", [Roles.Admin], Permissions.OrdersServe));
    }

    [Fact]
    public void Someone_with_a_revoked_feature_cannot_hand_it_out_or_edit_their_own_role()
    {
        var service = Service(Access([Permissions.RolesManage], [Permissions.FinanceView]), "anna", Roles.Manager);
        Assert.False(service.CanAssign(Roles.Manager));
        Assert.False(service.CanManage(Roles.Waiter, [Permissions.FinanceView]));
        Assert.True(service.CanManage(Roles.Waiter, []));
    }

    [Fact]
    public void An_extra_also_gives_what_it_needs() =>
        Assert.True(Access(Permissions.BookingsManage).Allows("anna", [Roles.Waiter], Permissions.BookingsView));

    [Fact]
    public void Nobody_manages_a_login_with_more_access_than_their_own()
    {
        var access = Access();
        var manager = Service(access, "mia", Roles.Manager);
        Assert.True(manager.CanManage(Roles.Waiter, [Permissions.FinanceView]));
        Assert.False(manager.CanManage(Roles.Waiter, [Permissions.RolesManage]));
        Assert.False(manager.CanManage(Roles.Admin, []));
        Assert.True(Service(access, "root", Roles.Admin).CanManage(Roles.Waiter, [Permissions.RolesManage]));
    }

    [Fact]
    public async Task Only_people_who_may_set_access_can_give_extras() =>
        await Assert.ThrowsAsync<DomainException>(() => Service(Access(), "mia", Roles.Manager).SavePersonalAccessAsync(Guid.NewGuid(), [Permissions.FinanceView], []));

    [Fact]
    public void Extras_need_a_login()
    {
        var staff = new StaffMember("S1", "Anna", "anna@example.com", "980", new DateOnly(2026, 1, 1));
        Assert.Throws<DomainException>(() => staff.SetPersonalAccess([Permissions.FinanceView], []));
        Assert.Throws<DomainException>(() => staff.SetPersonalAccess([], [Permissions.FinanceView]));
        staff.LinkUser("anna", "anna");
        staff.SetPersonalAccess([Permissions.FinanceView, Permissions.FinanceView], []);
        Assert.Equal([Permissions.FinanceView], staff.ExtraPermissions);
    }

    /// <summary>Anna is a waiter and Karl works in the kitchen; both can sign in.</summary>
    public class FakeLogins : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(IIdentityService.ListUserIdsInRolesAsync)) throw new NotSupportedException(method?.Name);
            var roles = (IReadOnlyCollection<string>)args![0]!;
            return Task.FromResult<IReadOnlyList<string>>(
                new[] { ("anna", Roles.Waiter), ("karl", Roles.Kitchen) }.Where(u => roles.Contains(u.Item2)).Select(u => u.Item1).ToList());
        }
    }

    private sealed class Clock : IClock
    {
        public DateTime UtcNow => new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public DateTime LocalNow => UtcNow;
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
        public DateTime ToLocal(DateTime utc) => utc;
    }

    [Fact]
    public async Task People_are_not_notified_about_what_was_revoked()
    {
        var access = new RoleAccess(null!);
        access.Load(Roles.BuiltIn.Select(r => (r.Name, r.Permissions.AsEnumerable())), [("karl", [], [Permissions.TicketsKitchen])]);
        Assert.Empty(await Notified(access));
    }

    [Theory]
    [InlineData(false, new[] { "karl" })]
    [InlineData(true, new[] { "anna", "karl" })]
    public async Task People_are_notified_about_what_they_were_given_personally(bool given, string[] expected)
    {
        var access = given ? Access(Permissions.TicketsKitchen) : Access();
        Assert.Equal(expected, await Notified(access));
    }

    private static async Task<List<string>> Notified(RoleAccess access)
    {
        // Nothing is saved, so no database is needed.
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=127.0.0.1;Port=1;Database=none").Options);
        var service = new NotificationService(db, DispatchProxy.Create<IIdentityService, FakeLogins>(), access, new StaffBranches(null!),
            new FakeUser(access, "root", Roles.Admin), new Clock());
        await service.AddForPermissionAsync(Permissions.TicketsKitchen, null, NotificationKind.Ticket, "New ticket", skipRolesWith: Permissions.OrdersOverride);
        return db.ChangeTracker.Entries<StaffNotification>().Select(e => e.Entity.UserId).Order().ToList();
    }
}
