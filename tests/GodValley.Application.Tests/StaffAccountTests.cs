using System.Buffers.Text;
using System.Text;
using GodValley.Application.Abstractions;
using GodValley.Application.Features.Staff;
using GodValley.Domain.Common;
using GodValley.Domain.Staff;
using GodValley.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace GodValley.Application.Tests;

public class StaffAccountTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    private Task<(Guid Id, string Name)> CreateAsync(string email) => resort.Do((StaffService s) => s.SaveAsync(new StaffInput
    {
        FullName = "Maya Gurung", Email = email, Phone = "9800000002", CreateLogin = true, Role = Roles.Waiter,
    }));

    private Task<StaffMember?> GetAsync(Guid id) => resort.Do((StaffService s) => s.GetAsync(id));

    [Fact]
    public async Task New_staff_sign_in_with_their_email_and_choose_their_password_through_the_link()
    {
        var (id, _) = await CreateAsync("maya@example.test");
        var link = await resort.Do((StaffService s) => s.SendPasswordLinkAsync(id, "https://resort.example.test/"));
        Assert.False(link.Emailed); // no mail server in the tests

        var parts = link.Url.Split(["?email=", "&code="], StringSplitOptions.None);
        Assert.Equal(("https://resort.example.test/Account/ResetPassword", "maya@example.test"), (parts[0], Uri.UnescapeDataString(parts[1])));
        var code = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[2]));
        await resort.Do(async (UserManager<ApplicationUser> users) =>
        {
            var login = (await users.FindByEmailAsync("maya@example.test"))!;
            Assert.False(await users.HasPasswordAsync(login));
            Assert.True((await users.ResetPasswordAsync(login, code, "Passw0rd1")).Succeeded);
            Assert.True(await users.CheckPasswordAsync(login, "Passw0rd1"));
        });
    }

    [Fact]
    public async Task The_list_shows_the_role()
    {
        var (id, _) = await CreateAsync("role@example.test");
        var list = await resort.Do((StaffService s) => s.ListAsync("role@example.test", null, null, 1, 20));
        Assert.Equal((id, Roles.Waiter), (list.Items.Single().Id, list.Items.Single().Role));
    }

    [Fact]
    public async Task Staff_complete_their_own_profile_and_an_edit_by_the_administrator_keeps_it()
    {
        var (id, _) = await CreateAsync("own@example.test");
        var before = (await GetAsync(id))!;
        await resort.AsStaff(before.UserId!, async (StaffService s) =>
        {
            await s.SaveMyProfileAsync(new StaffProfileInput
            {
                Photo = "/uploads/staff/me.jpg", BloodGroup = "O+", CitizenshipNumber = "12-34",
                Experience = [new() { From = new DateOnly(2019, 1, 1), To = new DateOnly(2021, 1, 1), Designation = "Waiter", Company = "Lake Cafe" }, new()],
                Education = [new() { From = new DateOnly(2015, 1, 1), Course = "Hotel management", College = "NATHM" }],
            });
            return true;
        });
        var input = await resort.Do((StaffService s) => s.GetInputAsync(id));
        input.FullName = "Maya Rai";
        await resort.Do((StaffService s) => s.SaveAsync(input));

        var after = (await GetAsync(id))!;
        Assert.Equal(("Maya Rai", "O+", "12-34", "/uploads/staff/me.jpg"), (after.FullName, after.BloodGroup, after.CitizenshipNumber, after.Photo));
        Assert.Equal("Lake Cafe", Assert.Single(after.Experience).Company);
        Assert.Null(Assert.Single(after.Education).To);
        Assert.Equal((before.Code, before.JoinDate, before.EmploymentStatus), (after.Code, after.JoinDate, after.EmploymentStatus));
    }

    [Fact]
    public async Task Staff_cannot_change_official_details()
    {
        var (id, _) = await CreateAsync("official@example.test");
        var input = await resort.Do((StaffService s) => s.GetInputAsync(id));
        var userId = (await GetAsync(id))!.UserId!;
        await Assert.ThrowsAsync<DomainException>(() => resort.AsStaff(userId, (StaffService s) => s.SaveAsync(input)));
        await Assert.ThrowsAsync<DomainException>(() => resort.AsStaff(userId, (StaffService s) => s.SendPasswordLinkAsync(id, "https://x.test")));
    }

    [Fact]
    public async Task Changing_the_email_changes_what_they_sign_in_with()
    {
        var (id, _) = await CreateAsync("old@example.test");
        var input = await resort.Do((StaffService s) => s.GetInputAsync(id));
        input.Email = "new@example.test";
        await resort.Do((StaffService s) => s.SaveAsync(input));

        Assert.Equal("new@example.test", (await GetAsync(id))!.UserName);
        await resort.Do(async (UserManager<ApplicationUser> users) =>
        {
            Assert.Null(await users.FindByEmailAsync("old@example.test"));
            Assert.Equal("new@example.test", (await users.FindByEmailAsync("new@example.test"))!.UserName);
        });
    }
}
