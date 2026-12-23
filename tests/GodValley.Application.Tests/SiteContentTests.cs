using GodValley.Application.Features.Cms;
using GodValley.Domain.Cms;
using GodValley.Domain.Common;

namespace GodValley.Application.Tests;

public class SiteContentTests
{
    private static readonly SitePageDef Home = SiteCatalog.Page("HOME");

    [Fact]
    public void Shows_the_standard_content_until_a_section_is_edited()
    {
        var page = SitePage.Build(Home, []);

        Assert.False(page["hero"].IsEdited);
        Assert.Equal("A Place to Make Unforgettable Memories.", page["hero"].Title);
        Assert.Equal(6, page["services"].Items.Count);
    }

    [Fact]
    public void Shows_what_was_saved_and_keeps_the_standard_picture_when_none_was_chosen()
    {
        var hero = new ContentBlock("HOME", "hero", "Our title", null, null, null);
        hero.SetLink("", "");

        var section = SitePage.Build(Home, [hero])["hero"];

        Assert.Equal("Our title", section.Title);
        Assert.Null(section.Subtitle);
        Assert.Equal("/images/site/hero.jpg", section.Image);
        Assert.False(section.HasLink);
    }

    [Theory]
    [InlineData(null, SiteTextSize.Standard)]
    [InlineData("80", 80)]
    [InlineData("500", SiteTextSize.Standard)]
    [InlineData("big", SiteTextSize.Standard)]
    public void Uses_the_standard_text_size_unless_a_listed_one_was_saved(string? saved, int expected) =>
        Assert.Equal(expected, SiteTextSize.Parse(saved));

    [Fact]
    public void A_list_that_was_emptied_stays_empty()
    {
        var services = new ContentBlock("HOME", "services", "Our services", null, null, null);
        services.KeepOwnItems();

        Assert.Empty(SitePage.Build(Home, [services])["services"].Items);
    }

    [Fact]
    public void Entries_are_shown_in_order_without_the_hidden_ones()
    {
        var second = new ContentBlock("HOME", "s2", "Second", null, null, null, 2, "services");
        var first = new ContentBlock("HOME", "s1", "First", null, null, null, 1, "services");
        var hidden = new ContentBlock("HOME", "s3", "Hidden", null, null, null, 0, "services");
        hidden.SetHidden(true);

        var section = SitePage.Build(Home, [second, first, hidden])["services"];

        Assert.Equal(["First", "Second"], section.Items.Select(i => i.Title));
        Assert.Equal(3, section.AllItems.Count);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("//evil.example")]
    [InlineData("data:text/html,x")]
    public void Unsafe_button_links_are_refused(string link) =>
        Assert.Throws<DomainException>(() => new ContentBlock("HOME", "hero", null, null, null, null).SetLink("Go", link));

    [Theory]
    [InlineData("booking")]
    [InlineData("https://example.com")]
    [InlineData("tel:+97725000000")]
    public void Pages_and_ordinary_links_are_accepted(string link)
    {
        var block = new ContentBlock("HOME", "hero", null, null, null, null);
        block.SetLink("Go", link);
        Assert.Equal(link, block.LinkUrl);
    }

    [Fact]
    public void Every_section_key_is_unique_and_every_standard_link_is_safe()
    {
        foreach (var page in SiteCatalog.Pages)
        {
            Assert.Equal(page.Sections.Count, page.Sections.Select(s => s.Key).Distinct().Count());
            foreach (var text in page.Sections.SelectMany(s => s.List?.Defaults.Append(s.Default) ?? [s.Default]))
                new ContentBlock(page.Key, "check", text.Title, text.Subtitle, text.Body, text.Image).SetLink(text.LinkText, text.LinkUrl);
        }
    }
}
