using GodValley.Application.Features.Packages;
using GodValley.Domain.Packages;

namespace GodValley.Application.Features.Bookings;

/// <summary>Keeps the rooms chosen on a booking form in step with the rooms that the chosen package includes.</summary>
public static class PackageRooms
{
    /// <summary>
    /// Adds free rooms for what the package includes and takes back rooms that an earlier package choice added.
    /// Rooms the person picked are left alone. <paramref name="adults"/> and <paramref name="children"/> are the whole party.
    /// </summary>
    public static void Fit(List<BookingRoomRequest> lines, IReadOnlyList<RoomAvailabilityDto> availability,
        IEnumerable<PackageLineInput>? items, int adults, int children)
    {
        var wanted = (items ?? []).Where(i => i.Kind == PackageItemKind.Room && i.SourceId is not null && i.Quantity > 0)
            .GroupBy(i => i.SourceId!.Value).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));

        foreach (var type in availability.GroupBy(a => a.Room.RoomTypeId))
        {
            var need = wanted.GetValueOrDefault(type.Key);
            var have = lines.Where(l => type.Any(a => a.Room.Id == l.RoomId)).Sum(l => l.Quantity);
            foreach (var card in type)
            {
                var line = lines.FirstOrDefault(l => l.RoomId == card.Room.Id);
                if (have > need && line is { FromPackage: > 0 })
                {
                    var drop = Math.Min(have - need, Math.Min(line.FromPackage, line.Quantity));
                    line.Quantity -= drop;
                    line.FromPackage -= drop;
                    have -= drop;
                    if (line.Quantity == 0) lines.Remove(line);
                    else
                    {
                        line.Adults = Math.Min(line.Adults, card.Room.MaxAdults * line.Quantity);
                        line.Children = Math.Min(line.Children, card.Room.MaxGuests * line.Quantity - line.Adults);
                    }
                }
                else if (have < need && card.FreeRooms > (line?.Quantity ?? 0))
                {
                    var add = Math.Min(need - have, card.FreeRooms - (line?.Quantity ?? 0));
                    if (line is null) lines.Add(line = new BookingRoomRequest { RoomId = card.Room.Id, Quantity = 0, Adults = 0, Children = 0 });
                    line.Quantity += add;
                    line.FromPackage += add;
                    have += add;
                    var others = lines.Where(l => l != line).ToList();
                    line.Adults = Math.Clamp(adults - others.Sum(l => l.Adults), 1, card.Room.MaxAdults * line.Quantity);
                    line.Children = Math.Clamp(children - others.Sum(l => l.Children), 0, card.Room.MaxGuests * line.Quantity - line.Adults);
                }
            }
        }
    }
}
