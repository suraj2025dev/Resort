using System.Text.Json;

namespace GodValley.Web.Components.Shared;

/// <summary>
/// A photo for the full-screen viewer in site.js. Put <see cref="Json"/> in the data-viewer attribute of an element; a click on
/// anything inside it with data-view="2" then opens the third photo, and the visitor can step through all of them.
/// </summary>
public sealed record ViewerPhoto(string Src, string? Title = null, string? Text = null, string? Note = null, string? Href = null, string? LinkText = null)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Json(IEnumerable<ViewerPhoto> photos) => JsonSerializer.Serialize(photos, Options);
}
