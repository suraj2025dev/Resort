using GodValley.Application.Common;

namespace GodValley.Application.Tests;

public class NumberToWordsTests
{
    [Theory]
    [InlineData(0, "Zero")]
    [InlineData(15, "Fifteen")]
    [InlineData(1_05_000, "One Lakh Five Thousand")]
    [InlineData(2_50_00_000, "Two Crore Fifty Lakh")]
    public void Uses_the_south_asian_numbering_system(long value, string expected) =>
        Assert.Equal(expected, NumberToWords.Convert(value));

    [Fact]
    public void Rupees_include_paisa() =>
        Assert.Equal("Twelve Thousand Four Hundred Thirty Rupees and Fifty Paisa Only", NumberToWords.Rupees(12_430.50m));
}
