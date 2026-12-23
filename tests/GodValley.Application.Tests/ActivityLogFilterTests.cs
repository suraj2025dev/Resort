using GodValley.Application.Features.Audit;
using GodValley.Domain.Audit;

namespace GodValley.Application.Tests;

public class ActivityLogFilterTests
{
    private static readonly Guid Dharan = Guid.NewGuid();
    private static readonly Guid Pokhara = Guid.NewGuid();
    private static readonly Guid Kitchen = Guid.NewGuid();

    private static ActivityLogEntry Entry(string at, string? userId, string name, ActivityAction action, string subject, string reference,
        string? details = null, Guid? branch = null) =>
        new(DateTime.Parse(at + "Z").ToUniversalTime(), userId, name, action, subject, Guid.NewGuid(), reference, details, null, branch);

    private static readonly ActivityLogEntry[] Log =
    [
        Entry("2026-12-20T18:14:59", "sita", "Sita Rai", ActivityAction.Updated, "Invoice", "INV1", "Status: Paid → Void", Dharan), // 20 Dec 23:59 local
        Entry("2026-12-20T18:15:00", "sita", "Sita Rai", ActivityAction.Created, "Booking", "GVR1", null, Pokhara), // 21 Dec 00:00 local
        Entry("2026-12-21T06:00:00", "hari", "Hari Lama", ActivityAction.Updated, "Invoice", "INV2", "Status: Paid → Void", Pokhara),
        Entry("2026-12-22T06:00:00", null, "System", ActivityAction.Created, "Booking", "GVR2", null, Dharan),
        Entry("2026-12-22T07:00:00", "guest", "Maya Guest", ActivityAction.Created, "Booking", "GVR3", null, Dharan),
    ];

    private static string Find(ActivityLogFilter filter) =>
        string.Join(",", filter.Apply(Log.AsQueryable(), ["sita", "hari"], ["hari"]).Select(e => e.Reference));

    [Fact]
    public void An_empty_filter_shows_everything() => Assert.Equal("INV1,GVR1,INV2,GVR2,GVR3", Find(new()));

    [Fact]
    public void Days_are_the_resorts_local_days()
    {
        Assert.Equal("INV1", Find(new(To: new(2026, 12, 20))));
        Assert.Equal("GVR1,INV2", Find(new(From: new(2026, 12, 21), To: new(2026, 12, 21))));
    }

    [Theory]
    [InlineData("void SITA", "INV1")]
    [InlineData("  invoice   void ", "INV1,INV2")]
    [InlineData("gvr2", "GVR2")]
    [InlineData("sita inv2", "")]
    public void Every_word_of_the_search_must_appear(string search, string expected) => Assert.Equal(expected, Find(new(search)));

    [Fact]
    public void Filters_by_branch_person_department_record_and_action()
    {
        Assert.Equal("GVR1,INV2", Find(new(BranchId: Pokhara)));
        Assert.Equal("INV1,GVR1", Find(new(Person: "sita")));
        Assert.Equal("INV2", Find(new(DepartmentId: Kitchen)));
        Assert.Equal("INV1,INV2", Find(new(Subject: "Invoice")));
        Assert.Equal("GVR1,GVR2,GVR3", Find(new(Action: ActivityAction.Created)));
        Assert.Equal("GVR1", Find(new(BranchId: Pokhara, Person: "sita", Subject: "Booking")));
    }

    [Fact]
    public void Customers_guests_and_background_work_are_not_staff() => Assert.Equal("GVR2,GVR3", Find(new(Person: ActivityLogFilter.NotStaff)));
}
