using System.Net;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Settings;
using GodValley.Domain.Bookings;
using GodValley.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GodValley.Application.Features.Bookings;

public class BookingService(
    IAppDbContext db,
    AvailabilityService availability,
    SettingsService settings,
    ICodeGenerator codes,
    IClock clock,
    IEmailService email,
    ILogger<BookingService> logger)
{
    public const string CodePrefix = "GVR";

    /// <summary>Prices a booking request without saving it, and lists anything that would stop it being booked.</summary>
    public async Task<BookingQuoteDto> QuoteAsync(PlaceBookingCommand cmd, CancellationToken ct = default)
    {
        var problems = new List<string>();
        Booking booking;
        try
        {
            var busy = await availability.BusyUnitIdsAsync(cmd.CheckIn, cmd.CheckOut, null, ct);
            booking = await BuildAsync(cmd, "QUOTE", busy, ContactDetails.WalkIn(), problems, ct);
        }
        catch (DomainException ex)
        {
            return new BookingQuoteDto(cmd.CheckIn, cmd.CheckOut, Math.Max(0, cmd.CheckOut.DayNumber - cmd.CheckIn.DayNumber), 0, 0, 0, [],
                new PriceBreakdown(0, 0, 0, 0, 0, 0), [ex.Message]);
        }

        var lines = new List<QuoteLineDto>();
        foreach (var r in booking.Rooms)
            lines.Add(new QuoteLineDto(r.RoomName, $"{r.Quantity} room(s) x {booking.Nights} night(s), {r.Adults} adult(s), {r.Children} child(ren)",
                r.LineTotal(booking.Nights)));
        if (booking.PackageId is not null)
            lines.Add(new QuoteLineDto(booking.PackageTitle!, $"{booking.PackageGuests} guest(s) x NPR {booking.PackageRatePerPerson:N0}", booking.PackageTotal));
        foreach (var s in booking.Services)
            lines.Add(new QuoteLineDto(s.Title, $"{s.BillableUnits} x NPR {s.Rate:N0}", s.LineTotal));

        return new BookingQuoteDto(booking.Stay.CheckIn, booking.Stay.CheckOut, booking.Nights, booking.TotalAdults, booking.TotalChildren,
            booking.TotalRoomCount, lines, booking.Price, problems);
    }

    /// <summary>Places a booking. Rooms are allocated under a lock so two guests can never get the same room.</summary>
    public async Task<(Guid Id, string Code)> PlaceAsync(PlaceBookingCommand cmd, CancellationToken ct = default)
    {
        var guest = cmd.Guest.ToContact();
        var code = await codes.NextAsync(CodePrefix, 6, ct);
        var booking = await db.RunExclusiveAsync("room-allocation", async () =>
        {
            var busy = await availability.BusyUnitIdsAsync(cmd.CheckIn, cmd.CheckOut, null, ct);
            var problems = new List<string>();
            var b = await BuildAsync(cmd, code, busy, guest, problems, ct, tracked: true);
            if (problems.Count > 0) throw new DomainException(string.Join(" ", problems));
            b.EnsureHasRooms();
            if (cmd.AdvancePayment > 0) b.RecordPayment(cmd.AdvancePayment, cmd.AdvancePaymentMethod);
            db.Bookings.Add(b);
            await db.SaveChangesAsync(ct);
            return b;
        }, ct);

        await TrySendConfirmationAsync(booking.Id, ct);
        return (booking.Id, booking.Code);
    }

    private async Task<Booking> BuildAsync(PlaceBookingCommand cmd, string code, HashSet<Guid> busy, ContactDetails guest,
        List<string> problems, CancellationToken ct, bool tracked = false)
    {
        var stay = StayPeriod.Create(cmd.CheckIn, cmd.CheckOut);
        var tax = await settings.GetTaxPolicyAsync(ct);
        var booking = Booking.Create(code, cmd.Source, guest, stay, tax, cmd.CustomerUserId, cmd.SpecialRequest, clock.Today);

        var roomIds = cmd.Rooms.Select(r => r.RoomId).Distinct().ToList();
        var query = db.Rooms.Include(r => r.Units).Where(r => roomIds.Contains(r.Id));
        var rooms = tracked ? await query.ToListAsync(ct) : await query.AsNoTracking().ToListAsync(ct);

        foreach (var group in cmd.Rooms.Where(r => r.Quantity > 0).GroupBy(r => r.RoomId))
        {
            var room = rooms.FirstOrDefault(r => r.Id == group.Key);
            if (room is null || !room.IsActive) { problems.Add("A selected room is no longer offered."); continue; }
            foreach (var line in group)
            {
                var units = AvailabilityService.Pick(room, busy, line.Quantity);
                if (units.Count < line.Quantity)
                {
                    problems.Add(units.Count == 0
                        ? $"{room.Name} is fully booked for these dates."
                        : $"Only {units.Count} {room.Name} room(s) are free for these dates.");
                    continue;
                }
                try
                {
                    booking.AddRoom(room, line.Quantity, line.Adults, line.Children, units);
                    foreach (var u in units) busy.Add(u.Id);
                }
                catch (DomainException ex) { problems.Add(ex.Message); }
            }
        }

        if (cmd.PackageId is { } packageId)
        {
            var package = await db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == packageId, ct);
            if (package is null) problems.Add("The selected package is no longer offered.");
            else booking.SetPackage(package, Math.Max(1, booking.TotalGuests));
        }

        var serviceIds = cmd.Services.Where(s => s.Quantity > 0).Select(s => s.ServiceId).ToList();
        if (serviceIds.Count > 0)
        {
            var services = await db.AdditionalServices.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToListAsync(ct);
            foreach (var req in cmd.Services.Where(s => s.Quantity > 0))
            {
                var service = services.FirstOrDefault(s => s.Id == req.ServiceId);
                if (service is null) { problems.Add("A selected service is no longer offered."); continue; }
                booking.AddService(service, req.Quantity);
            }
        }
        return booking;
    }

    public Task<Booking?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.Bookings.AsNoTracking().Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services)
            .FirstOrDefaultAsync(b => b.Id == id, ct);

    public Task<Booking?> GetByCodeAsync(string code, CancellationToken ct = default) =>
        db.Bookings.AsNoTracking().Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services)
            .FirstOrDefaultAsync(b => b.Code == code.Trim().ToUpper(), ct);

    public async Task<PagedResult<BookingListItemDto>> ListAsync(BookingFilter filter, CancellationToken ct = default)
    {
        var q = db.Bookings.AsNoTracking();
        if (filter.Status is { } status) q = q.Where(b => b.Status == status);
        if (filter.From is { } from) q = q.Where(b => b.Stay.CheckOut >= from);
        if (filter.To is { } to) q = q.Where(b => b.Stay.CheckIn <= to);
        if (filter.PackageOnly) q = q.Where(b => b.PackageId != null);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim().ToLower();
            q = q.Where(b => b.Code.ToLower().Contains(s) || b.Guest.FullName.ToLower().Contains(s)
                             || (b.Guest.Phone != null && b.Guest.Phone.Contains(s))
                             || (b.Guest.Email != null && b.Guest.Email.ToLower().Contains(s)));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(b => b.CreatedAtUtc).Page(filter.Page, filter.PageSize)
            .Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services).ToListAsync(ct);
        return new PagedResult<BookingListItemDto>(items.Select(ToListItem).ToList(), total, filter.Page, filter.PageSize);
    }

    public async Task<IReadOnlyList<BookingListItemDto>> ListForCustomerAsync(string userId, string? email, CancellationToken ct = default)
    {
        var items = await db.Bookings.AsNoTracking()
            .Where(b => b.CustomerUserId == userId || (email != null && b.Guest.Email == email))
            .OrderByDescending(b => b.Stay.CheckIn)
            .Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services).Take(50).ToListAsync(ct);
        return items.Select(ToListItem).ToList();
    }

    /// <summary>Bookings currently in the house, used to pick a room for room service.</summary>
    /// <summary>Guests who have checked in and not yet checked out (for room service).</summary>
    public async Task<IReadOnlyList<BookingListItemDto>> ListCheckedInAsync(CancellationToken ct = default)
    {
        var items = await db.Bookings.AsNoTracking().Where(b => b.Status == BookingStatus.CheckedIn)
            .Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services).ToListAsync(ct);
        return items.Select(ToListItem).OrderBy(b => b.GuestName).ToList();
    }

    public async Task<IReadOnlyList<BookingListItemDto>> ListInHouseAsync(CancellationToken ct = default)
    {
        var today = clock.Today;
        var items = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.CheckedIn
                        || ((b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.Pending) && b.Stay.CheckIn <= today && today < b.Stay.CheckOut))
            .Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services).ToListAsync(ct);
        return items.Select(ToListItem).OrderBy(b => b.GuestName).ToList();
    }

    public static BookingListItemDto ToListItem(Booking b) => new(b.Id, b.Code, b.Guest.FullName, b.Guest.Phone, b.Guest.Email,
        b.Stay.CheckIn, b.Stay.CheckOut, b.Nights, b.TotalAdults, b.TotalChildren, b.TotalRoomCount,
        string.Join(", ", b.Rooms.Select(r => $"{r.Quantity} x {r.RoomName}")), b.PackageTitle, b.SpecialRequest, b.Status,
        b.PaymentStatus, b.GrandTotal, b.AmountPaid, b.Source, b.CreatedAtUtc,
        b.Rooms.Select(r => new BookingRoomLineDto(r.RoomName, r.Quantity, r.RoomNumbers, r.RatePerNight, r.LineTotal(b.Nights))).ToList());

    public Task ConfirmAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, b => b.Confirm(), ct);
    public Task CheckInAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, b => b.CheckIn(clock.UtcNow), ct);
    public Task CheckOutAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, b => b.CheckOut(clock.UtcNow), ct);
    public Task CancelAsync(Guid id, string reason, string? remarks, CancellationToken ct = default) =>
        MutateAsync(id, b => b.Cancel(reason, remarks, clock.UtcNow), ct);
    public Task RecordPaymentAsync(Guid id, decimal amount, PaymentMethod method, CancellationToken ct = default) =>
        MutateAsync(id, b => b.RecordPayment(amount, method), ct);
    public Task SetNoteAsync(Guid id, string? note, CancellationToken ct = default) => MutateAsync(id, b => b.SetInternalNote(note), ct);

    /// <summary>Lets a signed-in customer cancel their own booking before check-in.</summary>
    public async Task CancelByCustomerAsync(Guid id, string userId, CancellationToken ct = default)
    {
        var booking = await db.Bookings.FirstOrDefaultAsync(b => b.Id == id && b.CustomerUserId == userId, ct)
                      ?? throw new NotFoundException("Booking");
        if (booking.Stay.CheckIn <= clock.Today) throw new DomainException("Bookings can only be cancelled online before the check-in day. Please call the resort.");
        booking.Cancel("Cancelled by guest online", null, clock.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    private async Task MutateAsync(Guid id, Action<Booking> action, CancellationToken ct)
    {
        var booking = await db.Bookings.Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services)
            .FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Booking");
        action(booking);
        await db.SaveChangesAsync(ct);
    }

    private async Task TrySendConfirmationAsync(Guid bookingId, CancellationToken ct)
    {
        try
        {
            var b = await GetAsync(bookingId, ct);
            if (b?.Guest.Email is null) return;
            var profile = await settings.GetProfileAsync(ct);
            var rows = string.Join("", b.Rooms.Select(r =>
                $"<tr><td>{WebUtility.HtmlEncode(r.RoomName)}</td><td>{r.Quantity}</td><td>{r.Adults} adult(s), {r.Children} child(ren)</td></tr>"));
            var html = $"""
                <h2>Thank you for booking with {WebUtility.HtmlEncode(profile.Name)}</h2>
                <p>Dear {WebUtility.HtmlEncode(b.Guest.FullName)}, we have received your booking <strong>#{b.Code}</strong>.</p>
                <p><strong>Dates:</strong> {b.Stay.CheckIn:dd MMM yyyy} to {b.Stay.CheckOut:dd MMM yyyy} ({b.Nights} night(s))</p>
                <table border="1" cellpadding="6" cellspacing="0"><tr><th>Room</th><th>Rooms</th><th>Guests</th></tr>{rows}</table>
                {(b.PackageTitle is null ? "" : $"<p><strong>Package:</strong> {WebUtility.HtmlEncode(b.PackageTitle)}</p>")}
                <p><strong>Grand total:</strong> NPR {b.GrandTotal:N2} (including service charge and VAT)</p>
                <p>Payment is taken at the resort at check-in. Please show this email or your booking number on arrival.</p>
                <p>{WebUtility.HtmlEncode(profile.Address ?? "")}<br/>{WebUtility.HtmlEncode(profile.Phones ?? "")}</p>
                """;
            await email.SendAsync(b.Guest.Email, $"Booking received #{b.Code}", html, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send booking confirmation for {BookingId}", bookingId);
        }
    }
}
