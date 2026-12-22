namespace GodValley.Web.Components.Shared;

/// <summary>The small room icons of the design, picked by the words in a room's amenities.</summary>
public static class AmenityIcons
{
    private static readonly (string Icon, string Label, string[] Words)[] Known =
    [
        ("room-wifi", "Wi-Fi", ["wifi", "wi-fi", "internet"]),
        ("nature", "View", ["view", "terrace", "garden", "balcony", "nature"]),
        ("minibar", "Mini bar", ["bar", "fridge", "refrigerator"]),
        ("tv", "TV", ["tv", "television"]),
        ("room-service", "Room service", ["room service", "dining", "host", "breakfast"]),
    ];

    public static IEnumerable<(string Icon, string Label)> For(IEnumerable<string> amenities)
    {
        var all = amenities.ToList();
        return Known.Where(k => all.Any(a => k.Words.Any(w => a.Contains(w, StringComparison.OrdinalIgnoreCase)))).Select(k => (k.Icon, k.Label));
    }
}
