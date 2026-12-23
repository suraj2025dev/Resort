namespace GodValley.Application.Features.Cms;

/// <summary>
/// The text size of the landing page and the menu, in percent of the size in the design. It is saved next to the content of the
/// home page. Small print never gets smaller than what is easy to read, whatever is chosen.
/// </summary>
public static class SiteTextSize
{
    public const string Page = "HOME";
    public const string Key = "text-size";
    public const int Standard = 65;

    public static readonly IReadOnlyList<(int Percent, string Name)> Choices =
        [(50, "Extra small"), (Standard, "Small (standard)"), (80, "Medium"), (100, "Large, as in the design")];

    /// <summary>The saved size, or the standard one when nothing usable was saved.</summary>
    public static int Parse(string? saved) =>
        int.TryParse(saved, out var percent) && Choices.Any(c => c.Percent == percent) ? percent : Standard;
}
