using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Bookings;
using GodValley.Application.Features.Branches;
using GodValley.Application.Features.Customers;
using GodValley.Application.Features.Notifications;
using GodValley.Application.Features.Settings;
using GodValley.Domain.Common;
using GodValley.Domain.Notifications;
using GodValley.Domain.Restaurant;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GodValley.Application.Features.Restaurant;

public class TableReservationCommand
{
    public GuestInput Guest { get; set; } = new();
    public DateOnly Date { get; set; }
    public TimeOnly Time { get; set; } = new(19, 0);
    [Range(1, 50)] public int Guests { get; set; } = 2;
    public Guid? TableId { get; set; }
    /// <summary>The location the guest chose.</summary>
    public Guid? BranchId { get; set; }
    [StringLength(2000)] public string? SpecialRequest { get; set; }
    public string? CustomerUserId { get; set; }
    public bool ByStaff { get; set; }
}

public sealed record TableReservationRowDto(Guid Id, string Code, DateOnly Date, TimeOnly Time, string GuestName, string? Phone,
    string? Email, int Guests, string? TableTitle, string? SpecialRequest, TableReservationStatus Status, DateTime CreatedAtUtc)
{
    public string? CustomerCode { get; init; }
    public string? BranchName { get; init; }
}

/// <summary>A table that seats the party, and whether it is taken at the asked time. <paramref name="HeldBy"/> is for staff only.</summary>
public sealed record TableSlotDto(DiningTable Table, HoldState State, string? HeldBy);

/// <summary>A table with its reservations of one day, earliest first.</summary>
public sealed record TableDayDto(Guid TableId, string Title, int Capacity, string? BranchName, IReadOnlyList<TableReservationRowDto> Reservations);

public class TableReservationService(IAppDbContext db, SettingsService settings, BranchService branches, ICodeGenerator codes, IClock clock,
    IEmailService email, ILogger<TableReservationService> logger, NotificationService notifications, ICurrentUser user,
    ICustomerDirectory customers)
{
    /// <summary>The free tables that seat the party at the given time, smallest table first. See <see cref="ListSlotAsync"/>.</summary>
    public async Task<IReadOnlyList<DiningTable>> FindFreeTablesAsync(DateOnly date, TimeOnly time, int guests, Guid? branchId = null,
        bool online = false, CancellationToken ct = default) =>
        (await ListSlotAsync(date, time, guests, branchId, online, ct)).Where(t => t.State == HoldState.Free).Select(t => t.Table).ToList();

    /// <summary>
    /// Every table that seats the party, smallest first, with the taken ones marked. The website passes
    /// <paramref name="online"/> and gets only the chosen branch's tables; staff get every table when no branch is given.
    /// </summary>
    public async Task<IReadOnlyList<TableSlotDto>> ListSlotAsync(DateOnly date, TimeOnly time, int guests, Guid? branchId = null,
        bool online = false, CancellationToken ct = default)
    {
        if (online)
        {
            var locations = await branches.ListForTablesAsync(ct);
            if (branchId is null && locations.Count > 1) throw new DomainException("Please choose a location first.");
            if (branchId is not null && locations.All(l => l.Id != branchId))
                throw new DomainException("This location does not take table reservations right now.");
        }
        var profile = await settings.GetProfileAsync(ct);
        if (time < profile.RestaurantOpens || time.Add(TableReservation.SlotLength) > profile.RestaurantCloses.Add(TimeSpan.FromMinutes(1)))
            throw new DomainException($"The restaurant takes reservations between {profile.RestaurantOpens:h:mm tt} and " +
                                      $"{profile.RestaurantCloses.Add(-TableReservation.SlotLength):h:mm tt}.");
        if (date.ToDateTime(time) < clock.LocalNow) throw new DomainException("Please choose a time in the future.");

        var tables = await db.DiningTables.AsNoTracking().Where(t => t.IsActive && t.Capacity >= guests)
            .Where(t => t.BranchId == branchId || (branchId == null && !online))
            .OrderBy(t => t.Capacity).ThenBy(t => t.Title).ToListAsync(ct);
        var sameDay = await db.TableReservations.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.Date == date && Holding.Contains(r.Status))
            .ToListAsync(ct);
        return tables.Select(t =>
        {
            var held = sameDay.Where(r => r.TableId == t.Id && r.Overlaps(date, time)).OrderBy(r => r.Time).ToList();
            return new TableSlotDto(t, held.Select(r => StateOf(r.Status)).DefaultIfEmpty(HoldState.Free).Max(),
                online || held.Count == 0 ? null : string.Join(", ", held.Select(r => $"{r.Guest.FullName} at {r.Time:h:mm tt}")));
        }).ToList();
    }

    private static readonly TableReservationStatus[] Holding =
        [TableReservationStatus.Pending, TableReservationStatus.Confirmed, TableReservationStatus.Arrived];

    public static HoldState StateOf(TableReservationStatus status) => status switch
    {
        TableReservationStatus.Pending => HoldState.OnHold,
        TableReservationStatus.Confirmed or TableReservationStatus.Arrived => HoldState.Reserved,
        _ => HoldState.Free,
    };

    /// <summary>The tables of the user's branch, or of all branches for the administrator, with what is reserved on a day.</summary>
    public async Task<IReadOnlyList<TableDayDto>> ListDayAsync(DateOnly date, Guid? branchId = null, CancellationToken ct = default)
    {
        var held = (await db.TableReservations.AsNoTracking().Where(r => r.Date == date && Holding.Contains(r.Status))
            .OrderBy(r => r.Time).ToListAsync(ct)).ToLookup(r => r.TableId);
        var tables = await db.DiningTables.AsNoTracking().Where(t => branchId == null || t.BranchId == branchId).OrderBy(t => t.Title).ToListAsync(ct);
        var names = await db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Title, ct);
        return tables.Where(t => t.IsActive || held[t.Id].Any())
            .Select(t => new TableDayDto(t.Id, t.Title, t.Capacity, t.BranchId is { } id ? names.GetValueOrDefault(id) : null, held[t.Id].Select(ToRow).ToList()))
            .OrderBy(t => t.BranchName).ToList();
    }

    public async Task<(Guid Id, string Code, string Table)> CreateAsync(TableReservationCommand cmd, CancellationToken ct = default)
    {
        var guest = cmd.Guest.ToContact();
        var customer = await customers.GetAsync(cmd.CustomerUserId, ct);
        var code = await codes.NextAsync("GVT", 6, ct);
        var reservation = await db.RunExclusiveAsync("table-allocation", async () =>
        {
            var free = await FindFreeTablesAsync(cmd.Date, cmd.Time, cmd.Guests, cmd.BranchId, online: !cmd.ByStaff, ct);
            var table = cmd.TableId is { } tid ? free.FirstOrDefault(t => t.Id == tid) : free.FirstOrDefault();
            if (table is null)
                throw new DomainException("We are extremely sorry, there are no available tables for this time. Please try another time or date.");
            var r = TableReservation.Create(code, guest, cmd.Date, cmd.Time, cmd.Guests, table, cmd.SpecialRequest, cmd.CustomerUserId,
                clock.LocalNow, confirmed: cmd.ByStaff);
            if (table.BranchId is { } id && await branches.GetAsync(id, ct) is { } branch) r.SetBranch(branch.Id, branch.Title);
            r.SetCustomerCode(customer?.Code);
            db.TableReservations.Add(r);
            await db.SaveChangesAsync(ct);
            return r;
        }, ct);
        await NotifyAsync(reservation, "New table reservation", ct);
        await db.SaveChangesAsync(ct);

        await TrySendEmailAsync(reservation, ct);
        return (reservation.Id, reservation.Code, reservation.TableTitle ?? "");
    }

    public async Task<PagedResult<TableReservationRowDto>> ListAsync(string? search, TableReservationStatus? status, DateOnly? date,
        int page, int pageSize, Guid? branchId = null, CancellationToken ct = default)
    {
        var q = db.TableReservations.AsNoTracking();
        if (status is not null) q = q.Where(r => r.Status == status);
        if (branchId is not null) q = q.Where(r => r.BranchId == branchId);
        if (date is not null) q = q.Where(r => r.Date == date);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(r => r.Code.ToLower().Contains(s) || r.Guest.FullName.ToLower().Contains(s) || (r.Guest.Phone != null && r.Guest.Phone.Contains(s))
                             || (r.CustomerCode != null && r.CustomerCode.ToLower().Contains(s)));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(r => r.Date).ThenByDescending(r => r.Time).Page(page, pageSize).ToListAsync(ct);
        return new PagedResult<TableReservationRowDto>(rows.Select(ToRow).ToList(), total, page, pageSize);
    }

    /// <summary>Table reservations made while signed in. Not matched on email alone, since registration does not verify it.</summary>
    public async Task<IReadOnlyList<TableReservationRowDto>> ListForCustomerAsync(string userId, CancellationToken ct = default)
    {
        var rows = await db.TableReservations.AsNoTracking()
            .Where(r => r.CustomerUserId == userId)
            .OrderByDescending(r => r.Date).Take(30).ToListAsync(ct);
        return rows.Select(ToRow).ToList();
    }

    public Task<TableReservation?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.TableReservations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);

    private static TableReservationRowDto ToRow(TableReservation r) => new(r.Id, r.Code, r.Date, r.Time, r.Guest.FullName, r.Guest.Phone,
        r.Guest.Email, r.Guests, r.TableTitle, r.SpecialRequest, r.Status, r.CreatedAtUtc) { BranchName = r.BranchName, CustomerCode = r.CustomerCode };

    /// <summary>Reserves the table for the guest, who is told by email.</summary>
    public async Task ConfirmAsync(Guid id, CancellationToken ct = default) => await TrySendEmailAsync(await MutateAsync(id, r => r.Confirm(), ct), ct);
    public Task MarkArrivedAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, r => r.MarkArrived(), ct);
    public Task MarkNoShowAsync(Guid id, CancellationToken ct = default) => MutateAsync(id, r => r.MarkNoShow(), ct);
    public Task CancelAsync(Guid id, string reason, CancellationToken ct = default) => MutateAsync(id, r => r.Cancel(reason), ct);

    /// <summary>A signed-in customer cancels one of their own reservations before its time.</summary>
    public async Task CancelByCustomerAsync(Guid id, string userId, CancellationToken ct = default)
    {
        var r = await db.TableReservations.FirstOrDefaultAsync(x => x.Id == id && x.CustomerUserId == userId, ct)
            ?? throw new NotFoundException("Reservation");
        if (r.Date.ToDateTime(r.Time) <= clock.LocalNow) throw new DomainException("This reservation time has passed and can no longer be cancelled online.");
        r.Cancel("Cancelled by guest online");
        await NotifyAsync(r, "Table reservation cancelled by the guest", ct);
        await db.SaveChangesAsync(ct);
    }

    private Task NotifyAsync(TableReservation r, string what, CancellationToken ct) =>
        notifications.AddForPermissionAsync(Permissions.TablesManage, r.BranchId, NotificationKind.TableReservation, $"{what}: {r.Guest.FullName}",
            $"{r.TableTitle}{(r.BranchName is null ? "" : $" at {r.BranchName}")}, {r.Date:dd MMM} at {r.Time:h:mm tt}, {r.Guests} guest(s)", "admin/table-reservations", ct: ct);

    private async Task<TableReservation> MutateAsync(Guid id, Action<TableReservation> action, CancellationToken ct)
    {
        user.Demand("You don't have access to manage table reservations.", Permissions.TablesManage);
        var r = await db.TableReservations.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Reservation");
        action(r);
        await db.SaveChangesAsync(ct);
        return r;
    }

    private async Task TrySendEmailAsync(TableReservation r, CancellationToken ct)
    {
        if (r.Guest.Email is null) return;
        var confirmed = r.Status == TableReservationStatus.Confirmed;
        var table = $"table for {r.Guests} on {r.Date:dd MMM yyyy} at {r.Time:h:mm tt}";
        try
        {
            await email.SendAsync(r.Guest.Email, confirmed ? $"Table reserved #{r.Code}" : $"Table request received #{r.Code}",
                $"<p>Dear {System.Net.WebUtility.HtmlEncode(r.Guest.FullName)},</p><p>" +
                (confirmed ? $"Your {table} is reserved (#{r.Code})."
                    : $"We have received your request for a {table} (#{r.Code}). We are holding the table and will email you when it is confirmed.") + "</p>" +
                (r.BranchName is null ? "" : $"<p>Location: {System.Net.WebUtility.HtmlEncode(r.BranchName)}</p>") + "<p>We look forward to serving you.</p>", ct);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Could not send table reservation email"); }
    }
}
