using System.Net;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Billing;
using GodValley.Application.Features.Branches;
using GodValley.Application.Features.Customers;
using GodValley.Application.Features.Notifications;
using GodValley.Application.Features.Rooms;
using GodValley.Application.Features.Settings;
using GodValley.Application.Features.Tasks;
using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Packages;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Rooms;
using GodValley.Domain.Common;
using GodValley.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GodValley.Application.Features.Bookings;

public class BookingService(
    IAppDbContext db,
    AvailabilityService availability,
    SettingsService settings,
    BranchService branches,
    ICodeGenerator codes,
    IClock clock,
    IEmailService email,
    IBookingLinks links,
    NotificationService notifications,
    TaskService tasks,
    ICustomerDirectory customers,
    ICurrentUser user,
    OnlineBookingLimiter limiter,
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
            lines.Add(new QuoteLineDto(r.RoomName, $"{r.Quantity} room(s) x {booking.Nights} night(s), {r.Adults} adult(s), {r.Children} child(ren)"
                + (r.PackageQuantity == 0 ? "" : r.ChargedQuantity == 0 ? ", included in the package" : $", {r.PackageQuantity} included in the package"),
                r.LineTotal(booking.Nights)));
        if (booking.HasPackage)
            lines.Add(new QuoteLineDto(booking.PackageTitle!, booking.PackageItems.Count == 0
                ? $"{booking.PackageGuests} guest(s) x NPR {booking.PackageRatePerPerson:N0}"
                : booking.PackageContents, booking.PackageTotal));
        foreach (var s in booking.Services)
            lines.Add(new QuoteLineDto(s.Title, $"{s.BillableUnits} x NPR {s.Rate:N0}", s.LineTotal));

        return new BookingQuoteDto(booking.Stay.CheckIn, booking.Stay.CheckOut, booking.Nights, booking.TotalAdults, booking.TotalChildren,
            booking.TotalRoomCount, lines, booking.Price, problems);
    }

    /// <summary>Places a booking. Rooms are allocated under a lock so two guests can never get the same room.</summary>
    public async Task<(Guid Id, string Code)> PlaceAsync(PlaceBookingCommand cmd, CancellationToken ct = default)
    {
        var guest = cmd.Guest.ToContact();
        var customer = await customers.GetAsync(cmd.CustomerUserId, ct);
        // Anyone can book on the website without paying, so those bookings are limited and only hold their rooms for a while.
        var byGuest = !user.Can(Permissions.BookingsManage);
        if (byGuest) limiter.EnsureAllowed(cmd.VisitorAddress, clock.UtcNow);
        var code = await codes.NextAsync(CodePrefix, 6, ct);
        var booking = await db.RunExclusiveAsync("room-allocation", async () =>
        {
            if (byGuest) await EnsureFewOnHoldAsync(guest, cmd.CustomerUserId, ct);
            var busy = await availability.BusyUnitIdsAsync(cmd.CheckIn, cmd.CheckOut, null, ct);
            var problems = new List<string>();
            var b = await BuildAsync(cmd, code, busy, guest, problems, ct, tracked: true);
            if (problems.Count > 0) throw new DomainException(string.Join(" ", problems));
            b.EnsureHasRooms();
            if (customer is not null) b.LinkToCustomer(customer.UserId, customer.Code);
            if (cmd.AdvancePayment > 0) b.RecordPayment(cmd.AdvancePayment, cmd.AdvancePaymentMethod);
            if (byGuest) b.HoldUntil(clock.UtcNow + OnlineBookingLimits.Hold);
            db.Bookings.Add(b);
            await db.SaveChangesAsync(ct);
            return b;
        }, ct);
        if (byGuest) limiter.Record(cmd.VisitorAddress, clock.UtcNow);

        // Saved separately, after the room lock is released.
        await NotifyAsync(booking, "New booking", ct);
        await tasks.SyncBookingAsync(booking, ct);
        await db.SaveChangesAsync(ct);
        await TrySendConfirmationAsync(booking.Id, ct);
        return (booking.Id, booking.Code);
    }

    private async Task EnsureFewOnHoldAsync(ContactDetails guest, string? customerUserId, CancellationToken ct)
    {
        var onHold = await db.Bookings.IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.Status == BookingStatus.Pending && b.HoldUntilUtc != null && b.AmountPaid <= 0)
            .Select(b => new { b.Guest.Email, b.Guest.Phone, b.CustomerUserId }).ToListAsync(ct);
        var (email, phone) = (guest.Email?.ToLowerInvariant(), PhoneKey(guest.Phone));
        var mine = onHold.Count(b => (email is not null && b.Email?.ToLowerInvariant() == email) || (phone is not null && PhoneKey(b.Phone) == phone)
                                     || (customerUserId is not null && b.CustomerUserId == customerUserId));
        if (mine >= OnlineBookingLimits.OnHoldPerGuest)
            throw new DomainException($"You already have {mine} bookings waiting to be confirmed. Please contact us to book more.");
    }

    /// <summary>The last ten digits, so a number is the same with and without its country code.</summary>
    private static string? PhoneKey(string? phone)
    {
        var digits = new string((phone ?? "").Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? null : digits[^Math.Min(10, digits.Length)..];
    }

    /// <summary>
    /// Cancels bookings made on the website that nobody confirmed in time, so their rooms can be booked again. Runs in the
    /// background, without a signed-in user. Returns how many it released.
    /// </summary>
    public async Task<int> ReleaseExpiredAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var expired = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.Pending && b.HoldUntilUtc <= now && b.AmountPaid <= 0)
            .OrderBy(b => b.HoldUntilUtc).Select(b => b.Id).Take(200).ToListAsync(ct);
        var released = 0;
        foreach (var id in expired)
        {
            var booking = await db.RunExclusiveAsync("room-allocation", async () =>
            {
                var b = await db.Bookings.Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services).FirstAsync(b => b.Id == id, ct);
                if (!b.IsOnHold) return null; // confirmed a moment ago
                b.Cancel("Not confirmed in time", null, now);
                await NotifyAsync(b, "Booking released, not confirmed in time", ct);
                await tasks.SyncBookingAsync(b, ct);
                await db.SaveChangesAsync(ct);
                return b;
            }, ct);
            if (booking is null) continue;
            released++;
            await TrySendReleasedAsync(booking, ct);
        }
        return released;
    }

    private async Task<Booking> BuildAsync(PlaceBookingCommand cmd, string code, HashSet<Guid> busy, ContactDetails guest,
        List<string> problems, CancellationToken ct, bool tracked = false)
    {
        var stay = StayPeriod.Create(cmd.CheckIn, cmd.CheckOut);
        var tax = await settings.GetTaxPolicyAsync(ct);
        var booking = Booking.Create(code, cmd.Source, guest, stay, tax, cmd.CustomerUserId, cmd.SpecialRequest, clock.Today);

        var roomIds = cmd.Rooms.Select(r => r.RoomId).Distinct().ToList();
        var query = db.Rooms.Include(r => r.Units).Where(r => r.Units.Any(u => roomIds.Contains(u.Id)));
        var types = tracked ? await query.ToListAsync(ct) : await query.AsNoTracking().ToListAsync(ct);

        var offers = RoomOffer.From(types);
        foreach (var line in cmd.Rooms.Where(r => r.Quantity > 0))
        {
            var offer = offers.FirstOrDefault(o => o.Units.Any(u => u.Id == line.RoomId));
            if (offer is null) { problems.Add("A selected room is no longer offered."); continue; }
            var units = AvailabilityService.Pick(offer.Units, busy, line.Quantity);
            if (units.Count < line.Quantity)
            {
                problems.Add(units.Count == 0
                    ? $"{offer.Type.Name} is fully booked for these dates."
                    : $"Only {units.Count} {offer.Type.Name} room(s) are free for these dates.");
                continue;
            }
            try
            {
                booking.AddRoom(offer.Type, line.Quantity, line.Adults, line.Children, units);
                foreach (var u in units) busy.Add(u.Id);
            }
            catch (DomainException ex) { problems.Add(ex.Message); }
        }

        if (!user.Can(Permissions.BookingsManage))
        {
            if (cmd.Rooms.Sum(r => Math.Max(0, r.Quantity)) > OnlineBookingLimits.Rooms)
                problems.Add($"Up to {OnlineBookingLimits.Rooms} rooms can be booked online. Please contact us for a larger group.");
            if (stay.Nights > OnlineBookingLimits.Nights)
                problems.Add($"Up to {OnlineBookingLimits.Nights} nights can be booked online. Please contact us for a longer stay.");
        }

        await SetBranchAsync(booking, cmd, offers, problems, ct);

        var guests = Math.Max(1, booking.TotalGuests);
        if (cmd.PackageId is { } packageId)
        {
            var package = await db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == packageId, ct);
            if (package is null) problems.Add("The selected package is no longer offered.");
            else booking.SetPackage(package, guests);
        }
        if (cmd.CustomPackage is { } custom)
        {
            // The guest-facing pages never send this: only staff can change what a package holds or costs.
            user.Demand(Denied, Permissions.BookingsManage);
            booking.CustomisePackage(booking.PackageId, custom.Title, custom.RatePerPerson, guests, custom.Items.Select(i => i.ToData()));
        }
        foreach (var (typeId, title, count) in booking.MissingPackageRooms())
        {
            var branchId = booking.BranchId;
            var here = await db.Rooms.AnyAsync(r => r.Id == typeId && r.Units.Any(u => u.IsActive && u.BranchId == branchId), ct);
            problems.Add(here || booking.BranchName is null
                ? $"{booking.PackageTitle} includes {count} more {title}. Add it to the rooms of this booking."
                : $"{booking.PackageTitle} is not available at {booking.BranchName}, because it includes {title}. Choose another package or location.");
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

    /// <summary>A booking is for one location: the one its rooms are in, which must be the one the guest chose.</summary>
    private async Task SetBranchAsync(Booking booking, PlaceBookingCommand cmd, IReadOnlyList<RoomOffer> offers, List<string> problems, CancellationToken ct)
    {
        var unitIds = booking.RoomUnitIds;
        var branchIds = offers.Where(o => o.Units.Any(u => unitIds.Contains(u.Id))).Select(o => o.BranchId).Distinct().ToList();
        if (branchIds.Count == 0) return;
        if (branchIds.Count > 1 || (cmd.BranchId is not null && branchIds[0] != cmd.BranchId))
        {
            problems.Add("All rooms in one booking must be at the same location. Please make a separate booking for each location.");
            return;
        }
        if (!user.Can(Permissions.BookingsManage))
        {
            var locations = await branches.ListForRoomsAsync(ct);
            if (locations.Count > 0 && locations.All(l => l.Id != branchIds[0]))
            {
                problems.Add("This location does not take online bookings right now.");
                return;
            }
            if (locations.Count > 1 && cmd.BranchId is null)
            {
                problems.Add("Please choose a location first.");
                return;
            }
        }
        if (branchIds[0] is { } id && await branches.GetAsync(id, ct) is { } branch) booking.SetBranch(branch.Id, branch.Title);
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
        if (filter.BranchId is { } branchId) q = q.Where(b => b.BranchId == branchId);
        if (filter.PackageOnly) q = q.Where(b => b.PackageTitle != null);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim().ToLower();
            q = q.Where(b => b.Code.ToLower().Contains(s) || b.Guest.FullName.ToLower().Contains(s)
                             || (b.CustomerCode != null && b.CustomerCode.ToLower().Contains(s))
                             || (b.Guest.Phone != null && b.Guest.Phone.Contains(s))
                             || (b.Guest.Email != null && b.Guest.Email.ToLower().Contains(s)));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(b => b.CreatedAtUtc).Page(filter.Page, filter.PageSize)
            .Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services).ToListAsync(ct);
        return new PagedResult<BookingListItemDto>(items.Select(ToListItem).ToList(), total, filter.Page, filter.PageSize);
    }

    /// <summary>
    /// Bookings that belong to the customer's account: made while signed in, or linked after the customer proved
    /// ownership with the booking number and email. Bookings are not matched on email alone, because registration
    /// does not verify the email address.
    /// </summary>
    public async Task<IReadOnlyList<BookingListItemDto>> ListForCustomerAsync(string userId, CancellationToken ct = default)
    {
        var items = await db.Bookings.AsNoTracking()
            .Where(b => b.CustomerUserId == userId)
            .OrderByDescending(b => b.Stay.CheckIn)
            .Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services).Take(50).ToListAsync(ct);
        return items.Select(ToListItem).ToList();
    }

    /// <summary>Guests who have checked in and not yet checked out (for room service).</summary>
    public async Task<IReadOnlyList<BookingListItemDto>> ListCheckedInAsync(CancellationToken ct = default)
    {
        var items = await db.Bookings.AsNoTracking().Where(b => b.Status == BookingStatus.CheckedIn)
            .Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services).ToListAsync(ct);
        return items.Select(ToListItem).OrderBy(b => b.GuestName).ToList();
    }

    /// <summary>Bookings currently in the house (checked in, or arriving and not yet checked in), for billing.</summary>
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
        b.Rooms.Select(r => new BookingRoomLineDto(r.RoomName, r.Quantity, r.RoomNumbers, r.RatePerNight, r.LineTotal(b.Nights))).ToList()) { BranchName = b.BranchName, CustomerCode = b.CustomerCode };

    // Locked, so a booking can't be confirmed and released at the same moment.
    public Task ConfirmAsync(Guid id, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.BookingsManage);
        return db.RunExclusiveAsync("room-allocation", async () =>
        {
            await MutateAsync(id, b => b.Confirm(), ct);
            return true;
        }, ct);
    }

    public Task CheckInAsync(Guid id, CancellationToken ct = default) => CheckInAsync(id, b => b.CheckIn(clock.UtcNow), ct);

    /// <summary>Checks the guests in with the number of adults and children who actually arrived.</summary>
    public Task CheckInAsync(Guid id, int adults, int children, CancellationToken ct = default) =>
        CheckInAsync(id, b => b.CheckIn(clock.UtcNow, adults, children), ct);

    // Locked, so two bookings can't be checked in to the same room at the same moment.
    private Task CheckInAsync(Guid id, Action<Booking> checkIn, CancellationToken ct)
    {
        user.Demand(Denied, Permissions.BookingsManage);
        return db.RunExclusiveAsync("room-allocation", async () =>
        {
            await EnsureRoomsEmptyAsync(id, ct);
            await MutateAsync(id, checkIn, ct);
            return true;
        }, ct);
    }

    private async Task EnsureRoomsEmptyAsync(Guid id, CancellationToken ct)
    {
        var rooms = db.Bookings.Where(b => b.Id == id).SelectMany(b => b.Rooms.SelectMany(r => r.Units.Select(u => u.RoomUnitId)));
        // Every branch: a room is occupied no matter whose booking it is.
        var occupied = await db.Bookings.IgnoreQueryFilters().Where(b => b.Id != id && b.Status == BookingStatus.CheckedIn)
            .SelectMany(b => b.Rooms.SelectMany(r => r.Units.Select(u => new { u.RoomUnitId, u.RoomNumber, b.Code })))
            .FirstOrDefaultAsync(x => rooms.Contains(x.RoomUnitId), ct);
        if (occupied is not null)
            throw new DomainException($"Room {occupied.RoomNumber} is still occupied by booking {occupied.Code}. Check that guest out first.");
    }

    /// <summary>Checks the guests out and sends their rooms to housekeeping (status Cleaning).</summary>
    public async Task CheckOutAsync(Guid id, CancellationToken ct = default)
    {
        // The cashier may check the guest out right after settling the final bill.
        user.Demand(Denied, Permissions.BookingsManage, Permissions.BillingTake);
        await db.RunExclusiveAsync(BillingService.BillLock(id), async () =>
        {
            var booking = await db.Bookings.Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services)
                .FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Booking");
            // An advance that covers the stay is not enough: without the final bill there is no invoice, and room service stays unpaid.
            if (booking.Status == BookingStatus.CheckedIn && !await BillingService.IsBilledAsync(db, id, ct))
                throw new DomainException("Prepare the final bill before check-out, also when nothing is left to pay.");
            // Only an order whose own invoice was voided after the final bill can still be open here.
            var unpaid = await db.FoodOrders.Where(o => o.BookingId == id && o.Status == FoodOrderStatus.Open).Select(o => o.Code).FirstOrDefaultAsync(ct);
            if (booking.Status == BookingStatus.CheckedIn && unpaid is not null)
                throw new DomainException($"Room service order {unpaid} is not paid yet. Settle or cancel it before check-out.");
            booking.CheckOut(clock.UtcNow);
            var unitIds = booking.RoomUnitIds;
            var rooms = await db.Rooms.Include(r => r.Units).Where(r => r.Units.Any(u => unitIds.Contains(u.Id))).ToListAsync(ct);
            foreach (var room in rooms)
                foreach (var unit in room.Units.Where(u => unitIds.Contains(u.Id) && u.Status == RoomUnitStatus.InService).ToList())
                    room.SetUnitStatus(unit.Id, RoomUnitStatus.Cleaning);
            var numbers = string.Join(", ", booking.Rooms.SelectMany(r => r.Units).Select(u => u.RoomNumber));
            await notifications.AddForPermissionAsync(Permissions.RoomsStatus, booking.BranchId, NotificationKind.Room, $"Room {numbers} needs cleaning{(booking.BranchName is null ? "" : $" at {booking.BranchName}")}",
                $"{booking.Guest.FullName} checked out.", "admin/rooms?tab=housekeeping", ct: ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    /// <summary>What a booking would cost with the package changed this way. Nothing is saved.</summary>
    public async Task<PackageChangeDto> PreviewPackageAsync(ChangePackageCommand cmd, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.BookingsManage);
        var b = await db.Bookings.AsNoTracking().Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services)
            .FirstOrDefaultAsync(b => b.Id == cmd.BookingId, ct) ?? throw new NotFoundException("Booking");
        await ApplyPackageAsync(b, cmd, ct);
        return new PackageChangeDto(b.PackageTotal, b.RoomsTotal, b.ServicesTotal, b.Price, b.AmountPaid, b.Rooms
            .Select(r => $"{r.Quantity} x {r.RoomName} ({r.RoomNumbers})" + (r.PackageQuantity == 0 ? "" : r.ChargedQuantity == 0 ? ", in the package" : $", {r.PackageQuantity} in the package"))
            .ToList());
    }

    /// <summary>
    /// Changes the package of a booking to what this guest asked for. Rooms the package now includes are allocated under the
    /// same lock as new bookings.
    /// </summary>
    public Task ChangePackageAsync(ChangePackageCommand cmd, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.BookingsManage);
        return db.RunExclusiveAsync("room-allocation", async () =>
        {
            var b = await db.Bookings.Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services)
                .FirstOrDefaultAsync(b => b.Id == cmd.BookingId, ct) ?? throw new NotFoundException("Booking");
            await ApplyPackageAsync(b, cmd, ct);
            await tasks.SyncBookingAsync(b, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    /// <summary>Takes the package off a booking. Its rooms stay and are charged at their own rate again.</summary>
    public async Task RemovePackageAsync(Guid id, CancellationToken ct = default)
    {
        await EnsureNotBilledAsync(id, ct);
        await MutateAsync(id, b => b.SetPackage(null, 0), ct, syncTasks: true);
    }

    private async Task EnsureNotBilledAsync(Guid bookingId, CancellationToken ct, string cannot = "its package can no longer be changed")
    {
        if (await BillingService.IsBilledAsync(db, bookingId, ct))
            throw new DomainException($"The final bill of this booking is paid, so {cannot}.");
    }

    private async Task ApplyPackageAsync(Booking booking, ChangePackageCommand cmd, CancellationToken ct)
    {
        await EnsureNotBilledAsync(booking.Id, ct);
        if (cmd.PackageId is { } packageId && packageId != booking.PackageId && !await db.Packages.AnyAsync(p => p.Id == packageId, ct))
            throw new DomainException("The selected package no longer exists.");

        foreach (var lineId in cmd.ReleaseRoomLineIds) booking.RemoveRoom(lineId);
        void Customise() => booking.CustomisePackage(cmd.PackageId, cmd.Package.Title, cmd.Package.RatePerPerson, Math.Max(1, booking.TotalGuests),
            cmd.Package.Items.Select(i => i.ToData()));
        Customise();

        var missing = booking.MissingPackageRooms();
        if (missing.Count > 0)
        {
            if (booking.Status == BookingStatus.CheckedIn)
                throw new DomainException("Rooms can't be added to a package after check-in. Make a new booking for the extra room.");
            var busy = await availability.BusyUnitIdsAsync(booking.Stay.CheckIn, booking.Stay.CheckOut, booking.Id, ct);
            busy.UnionWith(booking.RoomUnitIds);
            foreach (var (typeId, title, count) in missing)
            {
                var type = await db.Rooms.AsNoTracking().Include(r => r.Units).FirstOrDefaultAsync(r => r.Id == typeId, ct)
                           ?? throw new DomainException($"{title} is no longer a room type.");
                var items = cmd.Package.Items.Where(i => i.Kind == PackageItemKind.Room && i.SourceId == typeId).ToList();
                AddPackageRooms(booking, type, busy, count, items.Max(i => i.Adults), items.Max(i => i.Children));
            }
            // The added rooms changed the number of guests the package is priced for.
            Customise();
        }
        booking.EnsureHasRooms();
    }

    /// <summary>Allocates free rooms of a type at the booking's branch, cheapest first, and spreads the guests over them.</summary>
    private static void AddPackageRooms(Booking booking, Room type, HashSet<Guid> busy, int count, int adults, int children)
    {
        var chosen = new List<List<RoomUnit>>();
        foreach (var offer in RoomOffer.From([type]).Where(o => o.BranchId == booking.BranchId))
        {
            var units = AvailabilityService.Pick(offer.Units, busy, count - chosen.Sum(c => c.Count));
            if (units.Count > 0) chosen.Add(units);
        }
        var found = chosen.Sum(c => c.Count);
        if (found < count)
            throw new DomainException(found == 0 ? $"{type.Name} is fully booked for these dates." : $"Only {found} more {type.Name} room(s) are free for these dates.");

        for (var i = 0; i < chosen.Count; i++)
        {
            var units = chosen[i];
            var last = i == chosen.Count - 1;
            // The last line takes everyone left, so too many guests is reported instead of dropped.
            var a = last ? Math.Max(1, adults) : Math.Clamp(adults - (chosen.Count - 1 - i), 1, units[0].MaxAdults * units.Count);
            var c = last ? children : Math.Clamp(children, 0, units[0].MaxGuests * units.Count - a);
            booking.AddRoom(type, units.Count, a, c, units);
            adults -= a;
            children -= c;
            foreach (var u in units) busy.Add(u.Id);
        }
    }

    public Task CancelAsync(Guid id, string reason, string? remarks, CancellationToken ct = default) =>
        MutateAsync(id, b => b.Cancel(reason, remarks, clock.UtcNow), ct, syncTasks: true);
    public Task RecordPaymentAsync(Guid id, decimal amount, PaymentMethod method, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.BookingsManage);
        return db.RunExclusiveAsync(BillingService.BillLock(id), async () =>
        {
            await EnsureNotBilledAsync(id, ct, "no advance can be added");
            await MutateAsync(id, b => b.RecordPayment(amount, method), ct);
            return true;
        }, ct);
    }
    public Task SetNoteAsync(Guid id, string? note, CancellationToken ct = default) => MutateAsync(id, b => b.SetInternalNote(note), ct);

    /// <summary>Lets a signed-in customer cancel their own booking before check-in.</summary>
    public async Task CancelByCustomerAsync(Guid id, string userId, CancellationToken ct = default)
    {
        var booking = await db.Bookings.FirstOrDefaultAsync(b => b.Id == id && b.CustomerUserId == userId, ct)
                      ?? throw new NotFoundException("Booking");
        CancelOnline(booking);
        await NotifyAsync(booking, "Booking cancelled by the guest", ct);
        await tasks.SyncBookingAsync(booking, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Finds a booking for a guest who knows both its number and the email it was made with.</summary>
    public async Task<Booking?> FindForGuestAsync(string code, string email, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(email)) return null;
        var c = code.Trim().TrimStart('#').ToUpper();
        var e = email.Trim().ToLower();
        return await db.Bookings.AsNoTracking().Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services)
            .FirstOrDefaultAsync(b => b.Code == c && b.Guest.Email != null && b.Guest.Email.ToLower() == e, ct);
    }

    /// <summary>Cancels a booking for a guest who proved ownership with its number and email.</summary>
    public async Task CancelByGuestAsync(string code, string email, CancellationToken ct = default)
    {
        var found = await FindForGuestAsync(code, email, ct) ?? throw new NotFoundException("Booking");
        var booking = await db.Bookings.FirstAsync(b => b.Id == found.Id, ct);
        CancelOnline(booking);
        await NotifyAsync(booking, "Booking cancelled by the guest", ct);
        await tasks.SyncBookingAsync(booking, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Adds a booking to a signed-in customer's account after they proved ownership with its number and email.</summary>
    public async Task<bool> LinkToCustomerAsync(string code, string email, string userId, CancellationToken ct = default)
    {
        var found = await FindForGuestAsync(code, email, ct) ?? throw new NotFoundException("Booking");
        if (found.CustomerUserId == userId) return false;
        if (found.CustomerUserId is not null) return false;
        var booking = await db.Bookings.FirstAsync(b => b.Id == found.Id, ct);
        booking.LinkToCustomer(userId, (await customers.GetAsync(userId, ct))?.Code);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Staff put a booking in the account of a registered customer they looked up, or take it out again (null).</summary>
    public async Task SetCustomerAsync(Guid id, string? customerUserId, CancellationToken ct = default)
    {
        // The cashier may do it while preparing the final bill.
        user.Demand(Denied, Permissions.BookingsManage, Permissions.BillingTake);
        var customer = customerUserId is null ? null : await customers.GetAsync(customerUserId, ct) ?? throw new NotFoundException("Customer");
        var booking = await db.Bookings.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Booking");
        if (!booking.IsActive) throw new DomainException("This booking is closed, so its customer can no longer be changed.");
        if (customer is null) booking.UnlinkCustomer();
        else booking.LinkToCustomer(customer.UserId, customer.Code);
        await db.SaveChangesAsync(ct);
    }

    private void CancelOnline(Booking booking)
    {
        if (booking.Status is not (BookingStatus.Pending or BookingStatus.Confirmed))
            throw new DomainException($"This booking is {Fmt(booking.Status)} and can no longer be cancelled online.");
        if (booking.Stay.CheckIn <= clock.Today) throw new DomainException("Bookings can only be cancelled online before the check-in day. Please call the resort.");
        booking.Cancel("Cancelled by guest online", null, clock.UtcNow);
    }

    private static string Fmt(BookingStatus s) => s switch { BookingStatus.CheckedIn => "checked in", BookingStatus.CheckedOut => "checked out", _ => s.ToString().ToLower() };

    private const string Denied = "You don't have access to manage bookings.";

    private async Task TrySendReleasedAsync(Booking b, CancellationToken ct)
    {
        if (b.Guest.Email is null) return;
        try
        {
            var profile = await settings.GetProfileAsync(ct);
            await email.SendAsync(b.Guest.Email, $"Booking released #{b.Code}", $"""
                <p>Dear {WebUtility.HtmlEncode(b.Guest.FullName)}, your booking <strong>#{b.Code}</strong> at {WebUtility.HtmlEncode(profile.Name)}
                for {b.Stay.CheckIn:dd MMM yyyy} to {b.Stay.CheckOut:dd MMM yyyy} could not be confirmed in time, so its rooms were released.</p>
                <p>If you still want to stay with us, please contact us or book again. We are sorry for the trouble.</p>
                <p>{WebUtility.HtmlEncode(profile.Phones ?? "")}</p>
                """, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not tell the guest that booking {BookingId} was released", b.Id);
        }
    }

    private Task NotifyAsync(Booking b, string what, CancellationToken ct) =>
        notifications.AddForPermissionAsync(Permissions.BookingsManage, b.BranchId, NotificationKind.Booking, $"{what}: {b.Guest.FullName}",
            $"#{b.Code}, {b.Stay.CheckIn:dd MMM} to {b.Stay.CheckOut:dd MMM}{(b.BranchName is null ? "" : $", {b.BranchName}")}"
            + (b is { IsOnHold: true, HoldUntilUtc: { } until } ? $". Confirm by {clock.ToLocal(until):dd MMM, h:mm tt} or its rooms are released" : ""), $"admin/bookings/{b.Id}", ct: ct);

    private async Task MutateAsync(Guid id, Action<Booking> action, CancellationToken ct, bool syncTasks = false)
    {
        user.Demand(Denied, Permissions.BookingsManage);
        var booking = await db.Bookings.Include(b => b.Rooms).ThenInclude(r => r.Units).Include(b => b.Services)
            .FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Booking");
        action(booking);
        if (syncTasks) await tasks.SyncBookingAsync(booking, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task TrySendConfirmationAsync(Guid bookingId, CancellationToken ct)
    {
        try
        {
            var b = await GetAsync(bookingId, ct);
            if (b?.Guest.Email is null) return;
            var profile = await settings.GetProfileAsync(ct);
            var branch = b.BranchId is { } branchId && (await branches.ListPublicAsync(ct)).Count > 1 ? await branches.GetAsync(branchId, ct) : null;
            var rows = string.Join("", b.Rooms.Select(r =>
                $"<tr><td>{WebUtility.HtmlEncode(r.RoomName)}</td><td>{r.Quantity}</td><td>{r.Adults} adult(s), {r.Children} child(ren)</td></tr>"));
            var html = $"""
                <h2>Thank you for booking with {WebUtility.HtmlEncode(profile.Name)}</h2>
                <p>Dear {WebUtility.HtmlEncode(b.Guest.FullName)}, we have received your booking <strong>#{b.Code}</strong>.</p>
                {(branch is null ? "" : $"<p><strong>Location:</strong> {WebUtility.HtmlEncode(branch.Title)}</p>")}
                <p><strong>Dates:</strong> {b.Stay.CheckIn:dd MMM yyyy} to {b.Stay.CheckOut:dd MMM yyyy} ({b.Nights} night(s))</p>
                <table border="1" cellpadding="6" cellspacing="0"><tr><th>Room</th><th>Rooms</th><th>Guests</th></tr>{rows}</table>
                {(b.PackageTitle is null ? "" : $"<p><strong>Package:</strong> {WebUtility.HtmlEncode(b.PackageTitle)}{(b.PackageContents.Length == 0 ? "" : ": " + WebUtility.HtmlEncode(b.PackageContents))}</p>")}
                <p><strong>Grand total:</strong> NPR {b.GrandTotal:N2} (including service charge and VAT)</p>
                {(b is { IsOnHold: true, HoldUntilUtc: { } until } ? $"<p>We are holding your rooms until <strong>{clock.ToLocal(until):dd MMM yyyy, h:mm tt}</strong> (Nepal time) while the resort confirms your booking. If it is not confirmed by then, the rooms are released.</p>" : "")}
                <p>Payment is taken at the resort at check-in. Please show this email or your booking number on arrival.</p>
                <p><a href="{WebUtility.HtmlEncode(links.ViewUrl(b.Code))}">View or manage your booking</a>. You can also open <em>My Booking</em> on our website and enter your booking number and this email address.</p>
                <p>{WebUtility.HtmlEncode(branch?.Address ?? profile.Address ?? "")}<br/>{WebUtility.HtmlEncode(branch?.Phones ?? profile.Phones ?? "")}</p>
                """;
            await email.SendAsync(b.Guest.Email, $"Booking received #{b.Code}", html, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send booking confirmation for {BookingId}", bookingId);
        }
    }
}
