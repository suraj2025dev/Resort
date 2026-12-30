using GodValley.Application.Features.Restaurant;

namespace GodValley.Web.Components.Shared;

/// <summary>Dishes for the full-screen viewer, with their description, price and a button to reserve a table.</summary>
public static class DishPhotos
{
    public static string Json(IEnumerable<DishDto> dishes) => ViewerPhoto.Json(dishes.Select(d =>
        new ViewerPhoto(d.Image ?? "images/food/platter.jpg", d.Title, d.Description, Fmt.Npr(d.Rate), "restaurant/reserve", "RESERVE A TABLE")));
}
