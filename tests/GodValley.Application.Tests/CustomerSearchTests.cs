using GodValley.Application.Features.Customers;

namespace GodValley.Application.Tests;

public class CustomerSearchTests
{
    [Theory]
    [InlineData("GVC000012")]
    [InlineData(" gvc000012 ")]
    [InlineData("#GVC 12")]
    [InlineData("gvc-000012")]
    [InlineData("000012")]
    [InlineData("12")]
    public void Reads_a_customer_code(string text) => Assert.Equal(new CustomerSearch("GVC000012", null), CustomerSearch.Parse(text));

    [Fact]
    public void Codes_can_outgrow_six_digits() => Assert.Equal("GVC1234567", CustomerSearch.Parse("GVC1234567")!.Code);

    [Theory]
    [InlineData("9801234567", "9801234567")]
    [InlineData("+977 980-1234567", "9801234567")]
    [InlineData("009779801234567", "9801234567")]
    [InlineData("01-4123456", "14123456")]
    public void Reads_a_phone_number_however_it_is_written(string text, string ending) =>
        Assert.Equal(new CustomerSearch(null, ending), CustomerSearch.Parse(text));

    [Fact]
    public void Reads_an_email_address() => Assert.Equal(new CustomerSearch(null, null, "RAM.12@EXAMPLE.COM"), CustomerSearch.Parse(" ram.12@example.com "));

    [Theory]
    [InlineData("@example.com")]
    [InlineData("ram@")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("GVC")]
    [InlineData("000")]
    [InlineData("Ram Thapa")]
    [InlineData("GVR000012")]
    public void Anything_else_is_not_searched(string? text) => Assert.Null(CustomerSearch.Parse(text));
}
