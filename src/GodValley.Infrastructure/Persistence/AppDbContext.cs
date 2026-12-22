using GodValley.Application.Abstractions;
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

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<ApplicationUser>(options), IAppDbContext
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
    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();
    public DbSet<ContentBlock> ContentBlocks => Set<ContentBlock>();
    public DbSet<GalleryImage> GalleryImages => Set<GalleryImage>();
    public DbSet<Testimonial> Testimonials => Set<Testimonial>();
    public DbSet<NewsletterSubscriber> NewsletterSubscribers => Set<NewsletterSubscriber>();
    public DbSet<Inquiry> Inquiries => Set<Inquiry>();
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

        // Ids are assigned by the domain (Guid v7), so EF must never treat a new child entity as existing.
        foreach (var entityType in builder.Model.GetEntityTypes().Where(t => typeof(Entity).IsAssignableFrom(t.ClrType)))
            builder.Entity(entityType.ClrType).Property(nameof(Entity.Id)).ValueGeneratedNever();
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<decimal>().HavePrecision(14, 2);
        configurationBuilder.Properties<string>().HaveMaxLength(500);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<AuditableEntity>())
        {
            if (entry.State == EntityState.Added) entry.Entity.CreatedAtUtc = now;
            else if (entry.State == EntityState.Modified) entry.Entity.UpdatedAtUtc = now;
        }
        var result = await base.SaveChangesAsync(cancellationToken);
        foreach (var entry in ChangeTracker.Entries<AggregateRoot>()) entry.Entity.ClearDomainEvents();
        return result;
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
