using GodValley.Application.Abstractions;
using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Rooms;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Dashboard;

public sealed record DashboardStatsDto(int AvailableRooms, int TotalRooms, int OpenFoodOrders, int ActiveReservations, decimal RevenueThisMonth,
    int ArrivalsToday, int DeparturesToday, int PendingBookings, int TableReservationsToday);

public class DashboardService(IAppDbContext db, IClock clock)
{
    public async Task<DashboardStatsDto> GetAsync(CancellationToken ct = default)
    {
        var today = clock.Today;
        var tomorrow = today.AddDays(1);
        BookingStatus[] holding = [BookingStatus.Pending, BookingStatus.Confirmed, BookingStatus.CheckedIn];

        var totalRooms = await db.Rooms.Where(r => r.IsActive).SelectMany(r => r.Units).CountAsync(u => (u.Status == RoomUnitStatus.InService || u.Status == RoomUnitStatus.Cleaning), ct);
        var busyTonight = await db.Bookings.Where(b => holding.Contains(b.Status) && b.Stay.CheckIn <= today && today < b.Stay.CheckOut)
            .SelectMany(b => b.Rooms.SelectMany(r => r.Units)).Select(u => u.RoomUnitId).Distinct().CountAsync(ct);
        var openOrders = await db.FoodOrders.CountAsync(o => o.Status == FoodOrderStatus.Open, ct);
        var activeReservations = await db.Bookings.CountAsync(b => holding.Contains(b.Status) && b.Stay.CheckOut >= today, ct);

        var monthStart = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-6);
        var revenue = await db.Invoices.Where(i => i.Status == InvoiceStatus.Paid && i.IssuedAtUtc >= monthStart).SumAsync(i => (decimal?)i.GrandTotal, ct) ?? 0;

        var arrivals = await db.Bookings.CountAsync(b => (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed) && b.Stay.CheckIn == today, ct);
        var departures = await db.Bookings.CountAsync(b => b.Status == BookingStatus.CheckedIn && b.Stay.CheckOut <= today, ct);
        var pending = await db.Bookings.CountAsync(b => b.Status == BookingStatus.Pending, ct);
        var tablesToday = await db.TableReservations.CountAsync(r => r.Date == today &&
            (r.Status == TableReservationStatus.Pending || r.Status == TableReservationStatus.Confirmed), ct);

        return new DashboardStatsDto(Math.Max(0, totalRooms - busyTonight), totalRooms, openOrders, activeReservations, revenue, arrivals, departures,
            pending, tablesToday);
    }
}
