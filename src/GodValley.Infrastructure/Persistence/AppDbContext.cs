using GodValley.Application.Abstractions;
using GodValley.Application.Features.Branches;
using GodValley.Domain.Audit;
using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Cms;
using GodValley.Domain.Common;
using GodValley.Domain.Inventory;
using GodValley.Domain.Notifications;
using GodValley.Domain.Packages;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Rooms;
using GodValley.Domain.Settings;
using GodValley.Domain.Staff;
using GodValley.Domain.Tasks;
using GodValley.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser? user = null) : IdentityDbContext<ApplicationUser>(options), IAppDbContext
{
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Package> Packages => Set<Package>();
    public DbSet<AdditionalService> AdditionalServices => Set<AdditionalService>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<FoodCategory> FoodCategories => Set<FoodCategory>();
    public DbSet<Dish> Dishes => Set<Dish>();
    public DbSet<DiningTable> DiningTables => Set<DiningTable>();
    public DbSet<TableReservation> TableReservations => Set<TableReservation>();
    public DbSet<FoodOrder> FoodOrders => Set<FoodOrder>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Designation> Designations => Set<Designation>();
    public DbSet<StaffMember> StaffMembers => Set<StaffMember>();
    public DbSet<WorkTask> WorkTasks => Set<WorkTask>();
    public DbSet<UnitOfMeasure> Units => Set<UnitOfMeasure>();
    public DbSet<Vendor> Vendors => Set<Vendor>();
    public DbSet<ItemCategory> ItemCategories => Set<ItemCategory>();
    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();
    public DbSet<ItemStock> ItemStocks => Set<ItemStock>();
    public DbSet<PurchaseBill> PurchaseBills => Set<PurchaseBill>();
    public DbSet<StockRequest> StockRequests => Set<StockRequest>();
    public DbSet<StockHandover> StockHandovers => Set<StockHandover>();
    public DbSet<ContentBlock> ContentBlocks => Set<ContentBlock>();
    public DbSet<GalleryImage> GalleryImages => Set<GalleryImage>();
    public DbSet<Testimonial> Testimonials => Set<Testimonial>();
    public DbSet<NewsletterSubscriber> NewsletterSubscribers => Set<NewsletterSubscriber>();
    public DbSet<Inquiry> Inquiries => Set<Inquiry>();
    public DbSet<GodValley.Domain.Messaging.Conversation> Conversations => Set<GodValley.Domain.Messaging.Conversation>();
    public DbSet<GodValley.Domain.Messaging.ChatMessage> ChatMessages => Set<GodValley.Domain.Messaging.ChatMessage>();
    public DbSet<ResortProfile> ResortProfiles => Set<ResortProfile>();
    public DbSet<CancellationReason> CancellationReasons => Set<CancellationReason>();
    public DbSet<CodeSequence> CodeSequences => Set<CodeSequence>();
    public DbSet<ActivityLogEntry> ActivityLog => Set<ActivityLogEntry>();
    public DbSet<StaffRole> StaffRoles => Set<StaffRole>();
    public DbSet<StaffNotification> StaffNotifications => Set<StaffNotification>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        LimitToBranch<Booking>(builder);
        LimitToBranch<TableReservation>(builder);
        LimitToBranch<RoomUnit>(builder);
        LimitToBranch<DiningTable>(builder);
        LimitToBranch<FoodOrder>(builder);
        LimitToBranch<Invoice>(builder);
        LimitToBranch<StaffMember>(builder);
        LimitToBranch<WorkTask>(builder);
        LimitToBranch<ItemStock>(builder);
        LimitToBranch<PurchaseBill>(builder);
        LimitToBranch<StockRequest>(builder);
        LimitToBranch<StockHandover>(builder);
        // A vendor without a branch serves all of them.
        builder.Entity<Vendor>().HasQueryFilter(v => !BranchLimited || v.BranchId == null || v.BranchId == OwnBranchId);
        builder.Entity<ActivityLogEntry>().HasQueryFilter(e => !BranchLimited || e.BranchId == OwnBranchId);

        // Ids are assigned by the domain (Guid v7), so EF must never treat a new child entity as existing.
        foreach (var entityType in builder.Model.GetEntityTypes().Where(t => typeof(Entity).IsAssignableFrom(t.ClrType)))
            builder.Entity(entityType.ClrType).Property(nameof(Entity.Id)).ValueGeneratedNever();
    }

    // Read by the query filters each time a query runs.
    private bool BranchLimited => user?.IsBranchLimited ?? false;
    private Guid? OwnBranchId => user?.BranchId;

    /// <summary>
    /// Staff only ever load records of their own branch, whichever query asks for them. Use IgnoreQueryFilters only for checks
    /// that must look at every branch, never to show another branch's records.
    /// </summary>
    private void LimitToBranch<T>(ModelBuilder builder) where T : class, IBranchOwned =>
        builder.Entity<T>().HasQueryFilter(e => !BranchLimited || e.BranchId == OwnBranchId);

    /// <summary>The same rule for saving: staff can't create, change, move or delete anything of another branch.</summary>
    private void EnsureOwnBranch()
    {
        if (!BranchLimited) return;
        var own = OwnBranchId;
        foreach (var entry in ChangeTracker.Entries<IBranchOwned>())
        {
            var before = entry.State is EntityState.Modified or EntityState.Deleted ? entry.OriginalValues.GetValue<Guid?>(nameof(IBranchOwned.BranchId)) : own;
            var after = entry.State is EntityState.Modified or EntityState.Added ? entry.Entity.BranchId : own;
            if (before != own || after != own || (own is null && entry.State is (EntityState.Added or EntityState.Modified or EntityState.Deleted)))
                throw new DomainException(own is null ? BranchService.NoBranch : BranchService.OtherBranch);
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<decimal>().HavePrecision(14, 2);
        configurationBuilder.Properties<string>().HaveMaxLength(500);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnsureOwnBranch();
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<AuditableEntity>())
        {
            if (entry.State == EntityState.Added) entry.Entity.CreatedAtUtc = now;
            else if (entry.State == EntityState.Modified) entry.Entity.UpdatedAtUtc = now;
        }
        return await base.SaveChangesAsync(cancellationToken);
    }

    public async Task<T> RunExclusiveAsync<T>(string lockKey, Func<Task<T>> work, CancellationToken cancellationToken = default)
    {
        if (Database.CurrentTransaction is not null) return await work();
        await using var tx = await Database.BeginTransactionAsync(cancellationToken);
        await Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext({0}))", [lockKey], cancellationToken);
        var result = await work();
        await tx.CommitAsync(cancellationToken);
        return result;
    }
}

/// <summary>Backs the human-readable code generator (GVR000001, INV000001, ...).</summary>
public class CodeSequence
{
    public string Prefix { get; set; } = "";
    public long LastValue { get; set; }
}
