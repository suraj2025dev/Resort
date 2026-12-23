using System.Net;
using System.Text.RegularExpressions;
using GodValley.Domain.Common;
using GodValley.Domain.Staff;

namespace GodValley.Application.Features.Branches;

/// <summary>Makes the address of a small Google map for a page from whatever staff have at hand: a place, a link or the embed code.</summary>
public static partial class MapLink
{
    private const string Search = "https://www.google.com/maps?output=embed&q=";

    /// <summary>The map shown next to a branch: its own one, or else its address on Google Maps. Null when there is nothing to show.</summary>
    public static string? For(Branch branch) => For(branch.ShowMap, branch.MapEmbedUrl, branch.Address);

    public static string? For(bool show, string? map, string? address) =>
        !show ? null : map ?? (string.IsNullOrWhiteSpace(address) ? null : ForPlace(address));

    public static string ForPlace(string place) => Search + Uri.EscapeDataString(Spaces().Replace(place.Trim(), " "));

    /// <summary>What to show in the form: the place that was typed, or the link.</summary>
    public static string? ForEditing(string? map) =>
        map?.StartsWith(Search, StringComparison.Ordinal) == true ? Uri.UnescapeDataString(map[Search.Length..]) : map;

    /// <summary>Accepts a place or address, coordinates, a Google Maps link, or the &lt;iframe&gt; code that Google Maps offers to copy.</summary>
    public static string? Parse(string? value)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        if (value.StartsWith('<'))
        {
            var src = IframeSrc().Match(value);
            return src.Success ? WebUtility.HtmlDecode(src.Groups[1].Value) : throw new DomainException($"This code has no map in it. {Help}");
        }
        if (GoogleWithoutScheme().IsMatch(value)) value = "https://" + value;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return ForPlace(value);

        if (uri.Host is "maps.app.goo.gl" or "goo.gl") throw new DomainException($"Short Google Maps links can't be shown on a page. {Help}");
        if (!GoogleHost().IsMatch(uri.Host) || uri.AbsolutePath.StartsWith("/maps/embed") || uri.Query.Contains("output=embed")) return value;

        // A link copied from the address bar. The pin (!3d!4d) is more exact than the middle of the map (@).
        if (Pin().Match(value) is { Success: true } pin) return ForPlace($"{pin.Groups[1].Value},{pin.Groups[2].Value}");
        if (Query().Match(uri.Query) is { Success: true } query) return ForPlace(WebUtility.UrlDecode(query.Groups[1].Value));
        if (Place().Match(uri.AbsolutePath) is { Success: true } place) return ForPlace(WebUtility.UrlDecode(place.Groups[1].Value));
        if (Middle().Match(value) is { Success: true } middle) return ForPlace($"{middle.Groups[1].Value},{middle.Groups[2].Value}");
        throw new DomainException($"This Google Maps link doesn't point to a place. {Help}");
    }

    private const string Help = "Type the address or place name, or in Google Maps choose Share > Embed a map and paste the code.";

    [GeneratedRegex("""<iframe[^>]*\ssrc=["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex IframeSrc();

    [GeneratedRegex(@"^((www\.|maps\.)?google\.[a-z.]+/|(maps\.app\.)?goo\.gl/)", RegexOptions.IgnoreCase)]
    private static partial Regex GoogleWithoutScheme();

    [GeneratedRegex(@"^(www\.|maps\.)?google\.[a-z]{2,3}(\.[a-z]{2})?$", RegexOptions.IgnoreCase)]
    private static partial Regex GoogleHost();

    [GeneratedRegex(@"!3d(-?[\d.]+)!4d(-?[\d.]+)")]
    private static partial Regex Pin();

    [GeneratedRegex(@"[?&](?:q|query)=([^&]+)")]
    private static partial Regex Query();

    [GeneratedRegex(@"/maps/(?:place|search)/([^/@]+)")]
    private static partial Regex Place();

    [GeneratedRegex(@"@(-?[\d.]+),(-?[\d.]+)")]
    private static partial Regex Middle();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
