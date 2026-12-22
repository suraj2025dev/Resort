using GodValley.Application.Features.Branches;

namespace GodValley.Application.Tests;

public class BranchTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData(" https://www.google.com/maps/embed?pb=1 ", "https://www.google.com/maps/embed?pb=1")]
    [InlineData("<iframe src=\"https://www.google.com/maps/embed?pb=1&amp;x=2\" width=\"600\"></iframe>", "https://www.google.com/maps/embed?pb=1&x=2")]
    public void Map_link_is_taken_from_the_code_google_maps_gives(string? pasted, string? expected) =>
        Assert.Equal(expected, BranchService.MapUrl(pasted));
}
