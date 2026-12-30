using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Branches;
using GodValley.Domain.Common;
using GodValley.Domain.Restaurant;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Restaurant;

public sealed record DishDto(Guid Id, string Title, Guid CategoryId, string Category, string? Description, decimal Rate, string? Image,
    bool IsAvailable, bool IsChefSpecial);

public sealed record TableStatusDto(Guid Id, string Title, string ShortCode, int Capacity, bool IsActive, TableState State, string? Detail)
{
    public string? BranchName { get; init; }
    /// <summary>Reserved by a guest whose reservation staff have not confirmed yet.</summary>
    public bool AwaitingConfirmation { get; init; }
}

/// <summary>Food categories, dishes and dining tables.</summary>
public class MenuService(IAppDbContext db, IClock clock, BranchService branches)
{
    public Task<List<FoodCategory>> ListCategoriesAsync(CancellationToken ct = default) =>
        db.FoodCategories.AsNoTracking().OrderBy(c => c.DisplayOrder).ThenBy(c => c.Title).ToListAsync(ct);

    public async Task SaveCategoryAsync(Guid? id, string title, string shortCode, int displayOrder, PrepStation station = PrepStation.Kitchen, CancellationToken ct = default)
    {
        if (await db.FoodCategories.AnyAsync(c => c.ShortCode == shortCode.Trim().ToUpper() && c.Id != id, ct))
            throw new DomainException($"Short code {shortCode} is already used.");
        if (id is null) db.FoodCategories.Add(new FoodCategory(title, shortCode, displayOrder, station));
        else (await db.FoodCategories.FirstAsync(c => c.Id == id, ct)).Update(title, shortCode, displayOrder, station);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteCategoryAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Dishes.AnyAsync(d => d.CategoryId == id, ct)) throw new DomainException("Move or delete the dishes in this category first.");
        var c = await db.FoodCategories.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return;
        db.FoodCategories.Remove(c);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<DishDto>> ListDishesAsync(bool availableOnly, Guid? categoryId = null, string? search = null,
        CancellationToken ct = default)
    {
        var q = db.Dishes.AsNoTracking().Include(d => d.Category).AsQueryable();
        if (availableOnly) q = q.Where(d => d.IsAvailable);
        if (categoryId is not null) q = q.Where(d => d.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(d => d.Title.ToLower().Contains(search.Trim().ToLower()));
        var list = await q.OrderBy(d => d.Category!.DisplayOrder).ThenBy(d => d.Title).ToListAsync(ct);
        return list.Select(d => new DishDto(d.Id, d.Title, d.CategoryId, d.Category?.Title ?? "", d.Description, d.Rate, d.Image,
            d.IsAvailable, d.IsChefSpecial)).ToList();
    }

    public async Task SaveDishAsync(DishInput input, CancellationToken ct = default)
    {
        Dish dish;
        if (input.Id is null)
        {
            dish = new Dish(input.Title, input.CategoryId, input.Rate);
            db.Dishes.Add(dish);
        }
        else dish = await db.Dishes.FirstOrDefaultAsync(d => d.Id == input.Id, ct) ?? throw new NotFoundException("Dish");
        dish.Update(input.Title, input.CategoryId, input.Description, input.Rate, input.IsAvailable, input.IsChefSpecial);
        dish.SetImage(input.Image);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteDishAsync(Guid id, CancellationToken ct = default)
    {
        var d = await db.Dishes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return;
        db.Dishes.Remove(d);
        await db.SaveChangesAsync(ct);
    }

    public Task<List<DiningTable>> ListTablesAsync(bool activeOnly = false, CancellationToken ct = default) =>
        db.DiningTables.AsNoTracking().Where(t => !activeOnly || t.IsActive).OrderBy(t => t.Title).ToListAsync(ct);

    public async Task SaveTableAsync(Guid? id, string title, string shortCode, int capacity, bool isActive, Guid? branchId = null, CancellationToken ct = default)
    {
        branchId = await branches.RequireAsync(branchId, "the table", ct);
        if (await db.DiningTables.AnyAsync(t => t.ShortCode == shortCode.Trim().ToUpper() && t.BranchId == branchId && t.Id != id, ct))
            throw new DomainException($"Short code {shortCode} is already used.");
        DiningTable table;
        if (id is null) db.DiningTables.Add(table = new DiningTable(title, shortCode, capacity));
        else table = await db.DiningTables.FirstAsync(t => t.Id == id, ct);
        if (table.BranchId is not null && table.BranchId != branchId
            && (await db.FoodOrders.AnyAsync(o => o.TableId == id && o.Status == FoodOrderStatus.Open, ct)
                || await db.TableReservations.AnyAsync(r => r.TableId == id && r.Date >= clock.Today
                    && (r.Status == TableReservationStatus.Pending || r.Status == TableReservationStatus.Confirmed), ct)))
            throw new DomainException("This table has an open order or upcoming reservations at its current branch. Finish or cancel them before moving it.");
        table.Update(title, shortCode, capacity, isActive);
        table.SetBranch(branchId);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteTableAsync(Guid id, CancellationToken ct = default)
    {
        var t = await db.DiningTables.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return;
        // Including those from before the table moved to this branch.
        if (await db.FoodOrders.IgnoreQueryFilters().AnyAsync(o => o.TableId == id, ct) || await db.TableReservations.IgnoreQueryFilters().AnyAsync(r => r.TableId == id, ct))
            throw new DomainException("This table has orders or reservations. Mark it inactive instead.");
        db.DiningTables.Remove(t);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Live state of every table: occupied (open order), reserved (reservation within two hours) or open.</summary>
    public async Task<IReadOnlyList<TableStatusDto>> ListTableStatesAsync(CancellationToken ct = default)
    {
        var tables = await db.DiningTables.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.Title).ToListAsync(ct);
        var names = await db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Title, ct);
        var openOrders = await db.FoodOrders.AsNoTracking().Where(o => o.Status == FoodOrderStatus.Open && o.TableId != null && o.InvoiceId == null)
            .Select(o => new { o.TableId, o.CustomerName, o.Code }).ToListAsync(ct);
        var now = clock.LocalNow;
        var today = DateOnly.FromDateTime(now);
        var reservations = await db.TableReservations.AsNoTracking()
            .Where(r => r.Date == today && (r.Status == TableReservationStatus.Pending || r.Status == TableReservationStatus.Confirmed))
            .ToListAsync(ct);
        var nowTime = TimeOnly.FromDateTime(now);
        return tables.Select(t => State(t) with { BranchName = t.BranchId is { } id ? names.GetValueOrDefault(id) : null })
            .OrderBy(t => t.BranchName).ToList();

        TableStatusDto State(DiningTable t)
        {
            var order = openOrders.FirstOrDefault(o => o.TableId == t.Id);
            if (order is not null) return new TableStatusDto(t.Id, t.Title, t.ShortCode, t.Capacity, t.IsActive, TableState.Occupied, order.CustomerName ?? order.Code);
            var res = reservations.Where(r => r.TableId == t.Id && r.Overlaps(today, nowTime)).OrderByDescending(r => r.Status).ThenBy(r => r.Time).FirstOrDefault();
            return res is not null
                ? new TableStatusDto(t.Id, t.Title, t.ShortCode, t.Capacity, t.IsActive, TableState.Reserved, $"{res.Guest.FullName} at {res.Time:h:mm tt}") { AwaitingConfirmation = res.Status == TableReservationStatus.Pending }
                : new TableStatusDto(t.Id, t.Title, t.ShortCode, t.Capacity, t.IsActive, TableState.Open, null);
        }
    }
}

public class DishInput
{
    public Guid? Id { get; set; }
    [Required, StringLength(150)] public string Title { get; set; } = "";
    [Required] public Guid CategoryId { get; set; }
    [StringLength(1000)] public string? Description { get; set; }
    [Range(1, 1_000_000)] public decimal Rate { get; set; } = 250;
    public string? Image { get; set; }
    public bool IsAvailable { get; set; } = true;
    public bool IsChefSpecial { get; set; }
}
