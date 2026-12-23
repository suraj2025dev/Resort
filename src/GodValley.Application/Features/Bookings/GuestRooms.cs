namespace GodValley.Application.Features.Bookings;

/// <summary>Keeps the number of guests on a booking form in step with the rooms chosen for them.</summary>
public static class GuestRooms
{
    /// <summary>
    /// Shares the whole party out over the chosen rooms, filling them in order with at least one adult in each. Does nothing
    /// while everyone already has a room, so guests moved between rooms by hand stay where they are.
    /// </summary>
    /// <returns>The party, which grows when there are more rooms than adults.</returns>
    public static (int Adults, int Children) Fit(IReadOnlyList<BookingRoomRequest> lines, IReadOnlyList<RoomAvailabilityDto> availability, int adults, int children)
    {
        if (lines.Count == 0 || Placed(lines) == (adults, children)) return (adults, children);
        var adultsLeft = adults;
        var childrenLeft = children;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (availability.FirstOrDefault(a => a.Room.Id == line.RoomId)?.Room is not { } room) continue;
            var laterRooms = lines.Count - 1 - i;
            line.Adults = Math.Clamp(adultsLeft - laterRooms, 1, Math.Max(1, room.MaxAdults * line.Quantity));
            line.Children = Math.Clamp(childrenLeft, 0, Math.Max(0, room.MaxGuests * line.Quantity - line.Adults));
            adultsLeft -= line.Adults;
            childrenLeft -= line.Children;
        }
        return Include(lines, adults, children);
    }

    /// <summary>The party after the guests of the rooms were changed by hand: never smaller than the guests in the rooms.</summary>
    public static (int Adults, int Children) Include(IReadOnlyList<BookingRoomRequest> lines, int adults, int children)
    {
        var placed = Placed(lines);
        return (Math.Max(adults, placed.Adults), Math.Max(children, placed.Children));
    }

    public static (int Adults, int Children) Placed(IReadOnlyList<BookingRoomRequest> lines) => (lines.Sum(l => l.Adults), lines.Sum(l => l.Children));

    /// <summary>What to tell the person when the chosen rooms don't hold the whole party, otherwise null.</summary>
    public static string? Problem(IReadOnlyList<BookingRoomRequest> lines, int adults, int children)
    {
        if (lines.Count == 0) return null;
        var placed = Placed(lines);
        var missing = adults + children - placed.Adults - placed.Children;
        return missing <= 0 ? null
            : $"{missing} of {adults + children} guests still {(missing == 1 ? "needs" : "need")} a room. Add a room, or change the number of guests.";
    }
}
