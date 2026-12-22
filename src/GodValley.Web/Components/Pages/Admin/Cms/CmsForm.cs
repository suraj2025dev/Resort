using GodValley.Application.Features.Cms;

namespace GodValley.Web.Components.Pages.Admin.Cms;

/// <summary>What is being typed for a section or an entry in the Website CMS.</summary>
public sealed class CmsForm
{
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    public string? Body { get; set; }
    public string? LinkText { get; set; }
    public string? LinkUrl { get; set; }
    public List<string> Images { get; set; } = [];
    public bool Hidden { get; set; }

    // An empty button text means that the button was removed, so it is sent as "" and not as "never set".
    public SiteText ToText() => new(Title, Subtitle, Body, Images.FirstOrDefault(), LinkText ?? "", LinkUrl ?? "");

    public static CmsForm From(SiteSection s) => new()
    {
        Title = s.Title, Subtitle = s.Subtitle, Body = s.Body, LinkText = s.LinkText, LinkUrl = s.LinkUrl,
        Images = s.Image is null ? [] : [s.Image], Hidden = s.IsHidden,
    };

    public static CmsForm From(SiteItem i) => new()
    {
        Title = i.Title, Subtitle = i.Subtitle, Body = i.Body, LinkText = i.LinkText, LinkUrl = i.LinkUrl,
        Images = i.Image is null ? [] : [i.Image], Hidden = i.IsHidden,
    };
}
