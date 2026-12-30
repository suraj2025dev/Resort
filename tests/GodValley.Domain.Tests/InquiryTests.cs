using GodValley.Domain.Cms;
using GodValley.Domain.Common;

namespace GodValley.Domain.Tests;

public class InquiryTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 6, 0, 0, DateTimeKind.Utc);
    private static Inquiry Ask(string? customer = null) => new("Asha", "asha@example.test", null, null, "Do you have a pool?", customer);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Cannot_be_resolved_without_a_remark(string? remark)
    {
        var i = Ask();
        Assert.Throws<DomainException>(() => i.Resolve(InquiryAnswer.Call, remark, "Mina", Now));
        Assert.False(i.IsResolved);
    }

    [Fact]
    public void Keeps_who_resolved_it_how_and_with_what_conclusion()
    {
        var i = Ask();
        i.Resolve(InquiryAnswer.Call, " Told them the opening hours ", "Mina", Now);
        Assert.Equal((true, "Told them the opening hours", InquiryAnswer.Call, "Mina", Now), (i.IsResolved, i.ResponseNote, i.AnsweredBy!.Value, i.ResolvedByName, i.ResolvedAtUtc!.Value));
    }

    [Fact]
    public void Needs_a_new_remark_after_it_was_reopened()
    {
        var i = Ask();
        i.Resolve(InquiryAnswer.Email, "Answered", "Mina", Now);
        i.Reopen();
        Assert.False(i.IsResolved);
        Assert.Throws<DomainException>(() => i.Resolve(InquiryAnswer.Email, null, "Mina", Now));
    }

    [Fact]
    public void Only_customers_can_have_been_answered_in_messages()
    {
        Assert.Throws<DomainException>(() => Ask().Resolve(InquiryAnswer.Message, "Done", "Mina", Now));
        var i = Ask("customer");
        i.Resolve(InquiryAnswer.Message, "Done", "Mina", Now);
        Assert.True(i.IsResolved);
    }
}
