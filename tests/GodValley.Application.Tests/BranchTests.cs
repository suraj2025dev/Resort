using GodValley.Application.Features.Branches;
using GodValley.Domain.Common;

namespace GodValley.Application.Tests;

public class BranchTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData(" https://www.google.com/maps/embed?pb=1 ", "https://www.google.com/maps/embed?pb=1")]
    [InlineData("<iframe src=\"https://www.google.com/maps/embed?pb=1&amp;x=2\" width=\"600\"></iframe>", "https://www.google.com/maps/embed?pb=1&x=2")]
    public void Map_link_is_taken_from_the_code_google_maps_gives(string? pasted, string? expected) =>
        Assert.Equal(expected, MapLink.Parse(pasted));

    [Theory]
    [InlineData("Dharan,  Nepal", "Dharan, Nepal")]
    [InlineData("26.8065, 87.2846", "26.8065, 87.2846")]
    [InlineData("https://www.google.com/maps/place/God+Valley/@26.80,87.28,17z/data=!3m1!4b1!4m6!3m5!1s0x0!8m2!3d26.8065!4d87.2846!16s", "26.8065,87.2846")]
    [InlineData("https://www.google.com.np/maps/place/God+Valley+Resort/@26.80,87.28,17z", "God Valley Resort")]
    [InlineData("google.com/maps/@26.80,87.28,17z", "26.80,87.28")]
    [InlineData("https://maps.google.com/?q=Dharan%20Nepal", "Dharan Nepal")]
    public void Places_and_links_become_a_map_and_can_be_edited_again(string typed, string place)
    {
        var map = MapLink.Parse(typed);
        Assert.Equal(MapLink.ForPlace(place), map);
        Assert.Equal(place, MapLink.ForEditing(map));
    }

    [Theory]
    [InlineData("https://maps.app.goo.gl/abc123")]
    [InlineData("https://www.google.com/maps")]
    [InlineData("<b>map</b>")]
    public void Links_that_cannot_be_shown_are_refused(string typed) => Assert.Throws<DomainException>(() => MapLink.Parse(typed));

    [Fact]
    public void A_branch_without_a_map_shows_its_address_unless_maps_are_off()
    {
        Assert.Equal(MapLink.ForPlace("Dharan"), MapLink.For(true, null, "Dharan"));
        Assert.Equal("https://own", MapLink.For(true, "https://own", "Dharan"));
        Assert.Null(MapLink.For(true, null, " "));
        Assert.Null(MapLink.For(false, "https://own", "Dharan"));
    }
}
