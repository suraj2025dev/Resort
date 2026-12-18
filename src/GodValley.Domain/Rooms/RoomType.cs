using GodValley.Domain.Common;

namespace GodValley.Domain.Rooms;

/// <summary>A category of room such as Standard, Deluxe or Suite (managed in Settings).</summary>
public class RoomType : AggregateRoot
{
    public string Code { get; private set; } = "";
    public string Title { get; private set; } = "";

    private RoomType() { }

    public RoomType(string code, string title) => Update(code, title);

    public void Update(string code, string title)
    {
        Code = Guard.NotEmpty(code, "Code", 20).ToUpperInvariant();
        Title = Guard.NotEmpty(title, "Title", 100);
    }
}
