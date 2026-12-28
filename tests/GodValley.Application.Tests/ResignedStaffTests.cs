using GodValley.Application.Abstractions;
using GodValley.Application.Features.Staff;
using GodValley.Domain.Staff;
using GodValley.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace GodValley.Application.Tests;

public class ResignedStaffTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    [Fact]
    public async Task Resigning_locks_the_login_and_coming_back_opens_it()
    {
        var (id, _) = await resort.Do((StaffService s) => s.SaveAsync(new StaffInput
        {
            FullName = "Sita Rai", Email = "sita@example.test", Phone = "9800000001", CreateLogin = true, UserName = "sita",
            Password = "Passw0rd1", ConfirmPassword = "Passw0rd1", Role = Roles.Waiter,
        }));
        var (locked, stamp) = await LoginAsync();
        Assert.False(locked);

        await SetStatusAsync(id, EmploymentStatus.Resigned);
        var resigned = await LoginAsync();
        Assert.True(resigned.Locked);
        Assert.NotEqual(stamp, resigned.Stamp); // ends open sessions

        await SetStatusAsync(id, EmploymentStatus.FullTime);
        Assert.False((await LoginAsync()).Locked);
    }

    private async Task SetStatusAsync(Guid id, EmploymentStatus status)
    {
        var input = await resort.Do((StaffService s) => s.GetInputAsync(id));
        input.EmploymentStatus = status;
        await resort.Do((StaffService s) => s.SaveAsync(input));
    }

    private Task<(bool Locked, string? Stamp)> LoginAsync() => resort.Do(async (UserManager<ApplicationUser> users) =>
    {
        var u = (await users.FindByNameAsync("sita"))!;
        return (await users.IsLockedOutAsync(u), u.SecurityStamp);
    });
}
