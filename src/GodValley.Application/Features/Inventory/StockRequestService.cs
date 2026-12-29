using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
using GodValley.Application.Features.Notifications;
using GodValley.Domain.Common;
using GodValley.Domain.Inventory;
using GodValley.Domain.Notifications;
using GodValley.Domain.Staff;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Inventory;

public class StockLineInput
{
    public Guid ItemId { get; set; }
    public decimal Quantity { get; set; }
}

public class StockRequestInput
{
    public Guid? BranchId { get; set; }
    public Guid? DepartmentId { get; set; }
    public string? Note { get; set; }
    public List<StockLineInput> Lines { get; set; } = [];
}

public class HandoverInput
{
    /// <summary>Set when fulfilling a request; its branch and department are then used.</summary>
    public Guid? RequestId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? DepartmentId { get; set; }
    public Guid? ReceivedByStaffId { get; set; }
    /// <summary>Resort local time.</summary>
    public DateTime At { get; set; }
    public string? Note { get; set; }
    /// <summary>Lines with quantity 0 are skipped.</summary>
    public List<StockLineInput> Lines { get; set; } = [];
}

public sealed record StockRequestLineDto(Guid ItemId, string ItemName, string Unit, decimal Quantity, decimal QuantityGiven, decimal Remaining, decimal OnHand);

public sealed record StockRequestDto(Guid Id, string Code, DateTime RequestedAtUtc, Guid? BranchId, string? BranchName, Guid? DepartmentId, string DepartmentName,
    string RequestedByName, Guid? RequestedByStaffId, bool IsMine, string? Note, StockRequestStatus Status, string? ClosedByName, string? ClosedReason,
    IReadOnlyList<StockRequestLineDto> Lines)
{
    public bool IsOpen => Status is StockRequestStatus.Pending or StockRequestStatus.PartlyHandedOver;
}

/// <summary>An item given out. Usage from before handovers has no department or people.</summary>
public sealed record UsageRowDto(Guid Id, DateOnly Date, DateTime? AtUtc, string? HandoverCode, string? RequestCode, string ItemCode, string ItemName,
    decimal Quantity, string Unit, string? Department, string? ReceivedBy, string? HandedOverBy, string? Note, string? BranchName);

public sealed record ReceiverDto(Guid Id, string Name, Guid? DepartmentId);

/// <summary>Who is asking: used to fill in the request form.</summary>
public sealed record RequesterDto(Guid? DepartmentId, bool CanChooseDepartment);

/// <summary>
/// How items leave the stock: a department asks for them, and the inventory manager hands them over to a named staff member.
/// The manager can also hand items over without a request.
/// </summary>
public class StockRequestService(IAppDbContext db, ICodeGenerator codes, BranchService branches, NotificationService notifications, ICurrentUser user, IClock clock)
{
    private const string RequestsLink = "admin/inventory/requests";

    /// <summary>The inventory manager sees all requests of the branch, others their own and those of their department.</summary>
    public async Task<PagedResult<StockRequestDto>> ListAsync(bool openOnly, Guid? departmentId, Guid? branchId, int page, int pageSize, CancellationToken ct = default)
    {
        user.Demand(RequestDenied, Permissions.InventoryRequest, Permissions.InventoryManage);
        var q = db.StockRequests.AsNoTracking();
        if (!user.Can(Permissions.InventoryManage))
        {
            var own = (await RequesterAsync(ct))?.DepartmentId;
            q = q.Where(r => r.RequestedByUserId == user.UserId || (own != null && r.DepartmentId == own));
        }
        if (openOnly) q = q.Where(r => r.Status == StockRequestStatus.Pending || r.Status == StockRequestStatus.PartlyHandedOver);
        if (departmentId is not null) q = q.Where(r => r.DepartmentId == departmentId);
        if (branchId is not null) q = q.Where(r => r.BranchId == branchId);
        var total = await q.CountAsync(ct);
        // The oldest open request is the next to handle; in the full list the newest is the most interesting.
        var ordered = openOnly ? q.OrderBy(r => r.CreatedAtUtc).ThenBy(r => r.Id) : q.OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id);
        var rows = await ordered.Page(page, pageSize).Include(r => r.Lines).ThenInclude(l => l.Item!.Unit).ToListAsync(ct);
        var names = await branches.NamesAsync(ct);
        var itemIds = rows.SelectMany(r => r.Lines).Select(l => l.InventoryItemId).Distinct().ToList();
        var onHand = (await db.ItemStocks.AsNoTracking().Where(x => itemIds.Contains(x.ItemId)).Select(x => new { x.BranchId, x.ItemId, x.QuantityOnHand }).ToListAsync(ct))
            .ToDictionary(x => (x.BranchId, x.ItemId), x => x.QuantityOnHand);
        return new PagedResult<StockRequestDto>(rows.Select(r => new StockRequestDto(r.Id, r.Code, r.CreatedAtUtc, r.BranchId,
            r.BranchId is { } b ? names.GetValueOrDefault(b) : null, r.DepartmentId, r.DepartmentName, r.RequestedByName, r.RequestedByStaffId,
            r.RequestedByUserId == user.UserId, r.Note, r.Status, r.ClosedByName, r.ClosedReason,
            r.Lines.OrderBy(l => l.Id).Select(l => new StockRequestLineDto(l.InventoryItemId, l.Item!.Name, l.Item.Unit!.Symbol, l.Quantity, l.QuantityGiven,
                l.Remaining, onHand.GetValueOrDefault((r.BranchId, l.InventoryItemId)))).ToList())).ToList(), total, page, pageSize);
    }

    public async Task<RequesterDto> GetRequesterAsync(CancellationToken ct = default)
    {
        var department = (await RequesterAsync(ct))?.DepartmentId;
        return new RequesterDto(department, department is null || user.Can(Permissions.InventoryManage));
    }

    public async Task<string> RequestAsync(StockRequestInput input, CancellationToken ct = default)
    {
        user.Demand(RequestDenied, Permissions.InventoryRequest, Permissions.InventoryManage);
        CheckLines(input.Lines);
        var branchId = await branches.RequireAsync(input.BranchId, "the request", ct);
        var me = await RequesterAsync(ct);
        if (me?.DepartmentId is { } own && input.DepartmentId != own && !user.Can(Permissions.InventoryManage))
            throw new DomainException("You can only request items for your own department.");
        var department = await DepartmentAsync(input.DepartmentId, ct);
        var items = await ItemsAsync(input.Lines, ct);

        var request = new StockRequest(await codes.NextAsync("REQ", cancellationToken: ct), branchId, department.Id, department.Title, user.ToActor(), me?.Id, input.Note);
        foreach (var line in input.Lines) request.AddLine(items[line.ItemId], line.Quantity);
        db.StockRequests.Add(request);
        await notifications.AddForPermissionAsync(Permissions.InventoryManage, branchId, NotificationKind.Stock, $"{department.Title} requests items ({request.Code})",
            $"{user.ToActor().Name}: {Describe(input.Lines, items)}", RequestsLink, ct: ct);
        await db.SaveChangesAsync(ct);
        return request.Code;
    }

    /// <summary>Gives items to a staff member of a department and takes them out of stock.</summary>
    public async Task<string> HandOverAsync(HandoverInput input, CancellationToken ct = default)
    {
        user.Demand(InventoryService.Denied, Permissions.InventoryManage);
        if (input.Lines.Any(l => l.Quantity < 0)) throw new DomainException("A quantity can't be negative.");
        var lines = input.Lines.Where(l => l.Quantity > 0 || input.RequestId is null).ToList();
        CheckLines(lines);
        if (lines.Select(l => l.ItemId).Distinct().Count() != lines.Count) throw new DomainException("An item is listed twice. Put the whole quantity on one line.");
        if (input.At > clock.LocalNow.AddMinutes(1)) throw new DomainException("The handover time can't be in the future.");
        if (input.At == default) throw new DomainException("Enter the date and time of the handover.");
        if (input.ReceivedByStaffId is not { } receiverId) throw new DomainException("Choose the staff member who receives the items.");

        return await db.RunExclusiveAsync(InventoryService.StockLock, async () =>
        {
            StockRequest? request = null;
            if (input.RequestId is { } requestId)
                request = await db.StockRequests.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == requestId, ct) ?? throw new NotFoundException("Request");
            var branchId = request is null ? await branches.RequireAsync(input.BranchId, "the handover", ct) : request.BranchId;
            var department = await DepartmentAsync(request is null ? input.DepartmentId : request.DepartmentId ?? input.DepartmentId, ct);
            var receiver = await db.StaffMembers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == receiverId, ct) ?? throw new NotFoundException("Staff member");
            if (receiver.BranchId != branchId) throw new DomainException($"{receiver.FullName} works at another branch.");
            var items = await ItemsAsync(lines, ct);
            var stocks = await db.ItemStocks.Include(x => x.Item).Where(x => x.BranchId == branchId && items.Keys.Contains(x.ItemId)).ToDictionaryAsync(x => x.ItemId, ct);
            if (lines.FirstOrDefault(l => !stocks.ContainsKey(l.ItemId)) is { } missing) throw new DomainException($"There is no {items[missing.ItemId].Name} in stock.");

            var atUtc = DateTime.SpecifyKind(input.At - (clock.LocalNow - clock.UtcNow), DateTimeKind.Utc);
            if (request is not null && atUtc < request.CreatedAtUtc.AddMinutes(-1)) throw new DomainException("The handover can't be before the request was made.");
            var handover = new StockHandover(await codes.NextAsync("HND", cancellationToken: ct), branchId, request?.Id, department.Id, department.Title, receiver.Id,
                receiver.FullName, user.ToActor(), atUtc, input.Note);
            db.StockHandovers.Add(handover);
            foreach (var line in lines)
            {
                stocks[line.ItemId].HandOver(handover, line.Quantity, DateOnly.FromDateTime(input.At));
                request?.RecordHandover(line.ItemId, line.Quantity);
            }
            if (request is not null)
                notifications.AddForUser(request.RequestedByUserId, NotificationKind.Stock,
                    $"Items handed over for {request.Code}{(request.IsOpen ? " (partly)" : "")}", $"{Describe(lines, items)}, received by {receiver.FullName}", RequestsLink);
            await db.SaveChangesAsync(ct);
            return handover.Code;
        }, ct);
    }

    public Task DeclineAsync(Guid id, string reason, CancellationToken ct = default)
    {
        user.Demand(InventoryService.Denied, Permissions.InventoryManage);
        return ChangeAsync(id, r =>
        {
            r.Decline(reason, user.ToActor().Name);
            notifications.AddForUser(r.RequestedByUserId, NotificationKind.Stock,
                r.Status == StockRequestStatus.Declined ? $"Request {r.Code} was declined" : $"The rest of request {r.Code} won't be handed over", reason, RequestsLink);
        }, ct);
    }

    public Task CancelAsync(Guid id, CancellationToken ct = default) => ChangeAsync(id, r =>
    {
        if (r.RequestedByUserId != user.UserId) throw new DomainException("Only the person who made the request can cancel it.");
        r.Cancel(user.ToActor().Name);
    }, ct);

    // Under the same lock as handing over, so a request can't be cancelled while its items are being given out.
    private Task ChangeAsync(Guid id, Action<StockRequest> change, CancellationToken ct) => db.RunExclusiveAsync(InventoryService.StockLock, async () =>
    {
        change(await db.StockRequests.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Request"));
        await db.SaveChangesAsync(ct);
        return true;
    }, ct);

    /// <summary>Everything given out, newest first, one row per item.</summary>
    public async Task<PagedResult<UsageRowDto>> ListUsageAsync(string? search, Guid? departmentId, DateOnly? from, DateOnly? to, Guid? branchId, int page, int pageSize,
        CancellationToken ct = default)
    {
        user.Demand(InventoryService.Denied, Permissions.InventoryManage);
        var q = from i in db.ItemStocks.AsNoTracking()
                from t in i.Transactions
                where t.Type == StockTransactionType.Usage
                join h in db.StockHandovers on t.HandoverId equals (Guid?)h.Id into hs
                from h in hs.DefaultIfEmpty()
                select new { t, i.Item!.Code, i.Item.Name, i.BranchId, Unit = i.Item.Unit!.Symbol, h };
        if (branchId is not null) q = q.Where(x => x.BranchId == branchId);
        if (departmentId is not null) q = q.Where(x => x.h!.DepartmentId == departmentId);
        if (from is not null) q = q.Where(x => x.t.Date >= from);
        if (to is not null) q = q.Where(x => x.t.Date <= to);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(x => x.Name.ToLower().Contains(s) || x.Code.ToLower().Contains(s)
                || (x.h != null && (x.h.Code.ToLower().Contains(s) || x.h.ReceivedByName.ToLower().Contains(s))));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.t.Date).ThenByDescending(x => x.h!.HandedOverAtUtc).ThenByDescending(x => x.h!.Code).ThenByDescending(x => x.t.Id).Page(page, pageSize)
            .Select(x => new { x.t, x.Code, x.Name, x.BranchId, x.Unit, x.h, Request = db.StockRequests.Where(r => r.Id == x.h!.StockRequestId).Select(r => r.Code).FirstOrDefault() })
            .ToListAsync(ct);
        var names = await branches.NamesAsync(ct);
        return new PagedResult<UsageRowDto>(rows.Select(x => new UsageRowDto(x.t.Id, x.t.Date, x.h?.HandedOverAtUtc, x.h?.Code, x.Request, x.Code, x.Name, x.t.Quantity, x.Unit,
            x.h?.DepartmentName, x.h?.ReceivedByName, x.h?.HandedOverByName, x.h is null ? x.t.Note : x.h.Note,
            x.BranchId is { } b ? names.GetValueOrDefault(b) : null)).ToList(), total, page, pageSize);
    }

    /// <summary>Staff of a branch who can receive items.</summary>
    public async Task<IReadOnlyList<ReceiverDto>> ListReceiversAsync(Guid? branchId, CancellationToken ct = default)
    {
        user.Demand(InventoryService.Denied, Permissions.InventoryManage);
        return await db.StaffMembers.AsNoTracking().Where(s => s.BranchId == branchId && s.EmploymentStatus != EmploymentStatus.Resigned)
            .OrderBy(s => s.FullName).Select(s => new ReceiverDto(s.Id, s.FullName, s.DepartmentId)).ToListAsync(ct);
    }

    private Task<StaffMember?> RequesterAsync(CancellationToken ct) => db.StaffMembers.AsNoTracking().FirstOrDefaultAsync(s => s.UserId != null && s.UserId == user.UserId, ct);

    private async Task<Department> DepartmentAsync(Guid? id, CancellationToken ct) =>
        await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new DomainException("Choose the department.");

    private async Task<Dictionary<Guid, InventoryItem>> ItemsAsync(IEnumerable<StockLineInput> lines, CancellationToken ct)
    {
        var ids = lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await db.InventoryItems.Include(i => i.Unit).Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        return items.Count == ids.Count ? items : throw new NotFoundException("Item");
    }

    private static void CheckLines(List<StockLineInput> lines)
    {
        if (lines.Count == 0) throw new DomainException("Enter the quantity of at least one item.");
        if (lines.Any(l => l.ItemId == Guid.Empty)) throw new DomainException("Choose an item on every line, or remove the line.");
    }

    private static string Describe(IEnumerable<StockLineInput> lines, Dictionary<Guid, InventoryItem> items) =>
        string.Join(", ", lines.Select(l => $"{l.Quantity:0.###} {items[l.ItemId].Unit!.Symbol} {items[l.ItemId].Name}"));

    private const string RequestDenied = "You don't have access to request items.";
}
