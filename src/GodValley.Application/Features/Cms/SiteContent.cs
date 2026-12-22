using GodValley.Domain.Cms;

namespace GodValley.Application.Features.Cms;

/// <summary>The content of a section or of one entry in its list.</summary>
public sealed record SiteText(string? Title = null, string? Subtitle = null, string? Body = null, string? Image = null,
    string? LinkText = null, string? LinkUrl = null);

/// <summary>What can be edited, with the label shown in the admin panel. A field without a label is not used by that section.</summary>
public sealed record SiteFields(string? Title = null, string? Subtitle = null, string? Body = null, string? Image = null, bool Link = false,
    bool IconPicker = false);

/// <summary>A section that has a list of entries, such as the services on the home page.</summary>
public sealed record SiteListDef(string EntryName, SiteFields Fields, IReadOnlyList<SiteText> Defaults, int Max = 24);

/// <summary>
/// One section of the website: what it is called, what can be edited, and what it shows until it is edited.
/// <paramref name="Route"/> is set when the section is shown on another address than its page.
/// </summary>
public sealed record SiteSectionDef(string Page, string Key, string Name, SiteFields Fields, SiteText Default, SiteListDef? List = null, string? Route = null)
{
    public string Path => $"{Page}/{Key}";
}

/// <summary>A page in the Website CMS. <paramref name="Route"/> is the page shown in the preview.</summary>
public sealed record SitePageDef(string Key, string Name, string Route, IReadOnlyList<SiteSectionDef> Sections);

/// <summary>An entry of a list as the website shows it. The id is null for a standard entry that was never edited.</summary>
public sealed record SiteItem(Guid? Id, string? Title, string? Subtitle, string? Body, string? Image, string? LinkText, string? LinkUrl, bool IsHidden)
{
    public IReadOnlyList<string> Lines => SiteSection.SplitLines(Body);
    public bool HasLink => !string.IsNullOrWhiteSpace(LinkText);
}

/// <summary>Points at an entry of a list: by id, or by its place while the list still shows the standard entries.</summary>
public sealed record SiteItemRef(Guid? Id, int Index);

/// <summary>A section as the website shows it: the saved content, or the standard content while nothing was saved.</summary>
public sealed record SiteSection(SiteSectionDef Def, string? Title, string? Subtitle, string? Body, string? Image, string? LinkText, string? LinkUrl,
    bool IsHidden, bool IsEdited, IReadOnlyList<SiteItem> AllItems)
{
    public string Path => Def.Path;
    public bool HasLink => !string.IsNullOrWhiteSpace(LinkText);
    public string Href => string.IsNullOrWhiteSpace(LinkUrl) ? "booking" : LinkUrl;
    public IReadOnlyList<SiteItem> Items => AllItems.Where(i => !i.IsHidden).ToList();
    /// <summary>The text split at blank lines.</summary>
    public IReadOnlyList<string> Paragraphs => (Body ?? "").Replace("\r", "")
        .Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static IReadOnlyList<string> SplitLines(string? text) => (text ?? "").Replace("\r", "")
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>All sections of one page, by key.</summary>
public sealed class SitePage(IReadOnlyDictionary<string, SiteSection> sections)
{
    public SiteSection this[string key] => sections[key];
    public IEnumerable<SiteSection> Sections => sections.Values;

    /// <summary>Combines the standard content with what was saved in the Website CMS.</summary>
    public static SitePage Build(SitePageDef page, IReadOnlyCollection<ContentBlock> saved)
    {
        var result = new Dictionary<string, SiteSection>();
        foreach (var def in page.Sections)
        {
            var own = saved.FirstOrDefault(b => b.Section is null && b.Key == def.Key);
            var entries = saved.Where(b => b.Section == def.Key).OrderBy(b => b.DisplayOrder).ThenBy(b => b.CreatedAtUtc).ToList();
            IReadOnlyList<SiteItem> items = def.List is null ? []
                : entries.Count > 0 || own is { HasOwnItems: true }
                    ? entries.Select(b => new SiteItem(b.Id, b.Title, b.Subtitle, b.Body, b.Image, b.LinkText, b.LinkUrl, b.IsHidden)).ToList()
                    : def.List.Defaults.Select(d => new SiteItem(null, d.Title, d.Subtitle, d.Body, d.Image, d.LinkText, d.LinkUrl, false)).ToList();
            var std = def.Default;
            result[def.Key] = own is null
                ? new SiteSection(def, std.Title, std.Subtitle, std.Body, std.Image, std.LinkText, std.LinkUrl, false, false, items)
                // A picture that was removed goes back to the standard one, so a page never shows an empty frame.
                : new SiteSection(def, own.Title, own.Subtitle, own.Body, own.Image ?? std.Image, own.LinkText ?? std.LinkText, own.LinkUrl ?? std.LinkUrl,
                    own.IsHidden, true, items);
        }
        return new SitePage(result);
    }
}
