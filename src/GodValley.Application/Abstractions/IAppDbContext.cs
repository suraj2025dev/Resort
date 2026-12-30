using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Cms;
using GodValley.Domain.Inventory;
using GodValley.Domain.Packages;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Rooms;
using GodValley.Domain.Settings;
using GodValley.Domain.Staff;
using GodValley.Domain.Tasks;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Abstractions;

/// <summary>
/// The unit of work the use cases depend on. It is implemented by the EF Core context in Infrastructure.
/// Only aggregate roots are exposed; child entities are reached through their aggregate.
/// </summary>
public interface IAppDbContext
{
    DbSet<Room> Rooms { get; }
    DbSet<Package> Packages { get; }
    DbSet<AdditionalService> AdditionalServices { get; }
    DbSet<Booking> Bookings { get; }
    DbSet<FoodCategory> FoodCategories { get; }
    DbSet<Dish> Dishes { get; }
    DbSet<DiningTable> DiningTables { get; }
    DbSet<TableReservation> TableReservations { get; }
    DbSet<FoodOrder> FoodOrders { get; }
    DbSet<Invoice> Invoices { get; }
    DbSet<Branch> Branches { get; }
    DbSet<Department> Departments { get; }
    DbSet<Designation> Designations { get; }
    DbSet<StaffMember> StaffMembers { get; }
    DbSet<WorkTask> WorkTasks { get; }
    DbSet<UnitOfMeasure> Units { get; }
    DbSet<Vendor> Vendors { get; }
    DbSet<ItemCategory> ItemCategories { get; }
    DbSet<InventoryItem> InventoryItems { get; }
    DbSet<ItemStock> ItemStocks { get; }
    DbSet<PurchaseBill> PurchaseBills { get; }
    DbSet<StockRequest> StockRequests { get; }
    DbSet<StockHandover> StockHandovers { get; }
    DbSet<ContentBlock> ContentBlocks { get; }
    DbSet<GalleryImage> GalleryImages { get; }
    DbSet<Testimonial> Testimonials { get; }
    DbSet<NewsletterSubscriber> NewsletterSubscribers { get; }
    DbSet<Inquiry> Inquiries { get; }
    DbSet<GodValley.Domain.Messaging.Conversation> Conversations { get; }
    DbSet<GodValley.Domain.Messaging.ChatMessage> ChatMessages { get; }
    DbSet<ResortProfile> ResortProfiles { get; }
    DbSet<CancellationReason> CancellationReasons { get; }
    DbSet<GodValley.Domain.Audit.ActivityLogEntry> ActivityLog { get; }
    DbSet<StaffRole> StaffRoles { get; }
    DbSet<GodValley.Domain.Notifications.StaffNotification> StaffNotifications { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs the work inside a transaction holding an exclusive application lock for <paramref name="lockKey"/>.
    /// Used to stop two guests booking the last free room at the same moment.
    /// </summary>
    Task<T> RunExclusiveAsync<T>(string lockKey, Func<Task<T>> work, CancellationToken cancellationToken = default);
}
