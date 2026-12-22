using GodValley.Application.Abstractions;

namespace GodValley.Application.Tests;

public class PermissionTests
{
    [Fact]
    public void Granting_a_feature_also_grants_what_it_needs()
    {
        var result = Permissions.Normalize([Permissions.BookingsManage]);
        Assert.Contains(Permissions.BookingsView, result);
    }

    [Fact]
    public void Unknown_keys_are_dropped() => Assert.Empty(Permissions.Normalize(["nope", Permissions.Backoffice]));

    [Fact]
    public void Only_kitchen_waiters_and_supervisors_can_mark_dishes_served_and_only_supervisors_override()
    {
        string[] With(string permission) => Roles.BuiltIn.Where(r => r.Permissions.Contains(permission)).Select(r => r.Name).ToArray();
        Assert.Equal([Roles.Admin, Roles.Manager, Roles.Waiter, Roles.Kitchen], With(Permissions.OrdersServe));
        Assert.Equal([Roles.Admin, Roles.Manager], With(Permissions.OrdersOverride));
    }

    [Fact]
    public void Built_in_roles_list_everything_their_features_need()
    {
        foreach (var role in Roles.BuiltIn)
            Assert.Equal(Permissions.Normalize(role.Permissions).Order(), role.Permissions.Order());
    }
}
