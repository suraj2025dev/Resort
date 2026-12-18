using System.Globalization;

namespace GodValley.Web.Components.Shared;

public static class Fmt
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public static string Npr(decimal amount) => "NPR " + amount.ToString(amount % 1 == 0 ? "#,##0" : "#,##0.00", En);
    public static string Date(DateOnly d) => d.ToString("dd MMM yyyy", En);
    public static string Date(DateTime d) => d.ToString("dd MMM yyyy", En);
    public static string DateTime(DateTime d) => d.ToString("dd MMM yyyy, h:mm tt", En);
    public static string Time(TimeOnly t) => t.ToString("h:mm tt", En);
    public static string Ordinal(DateOnly d)
    {
        var day = d.Day;
        var suffix = (day % 100) is 11 or 12 or 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return $"{day}{suffix} {d.ToString("MMMM yyyy", En)}";
    }

    /// <summary>Splits PascalCase enum names into words, for example CheckedIn to "Checked In".</summary>
    public static string Words(Enum value) =>
        string.Concat(value.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? " " + c : c.ToString()));

    public static string Initials(string? name) =>
        string.Concat((name ?? "?").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => char.ToUpperInvariant(p[0])));
}
